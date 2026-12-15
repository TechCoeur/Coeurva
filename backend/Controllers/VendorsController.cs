using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

public record VendorRequest(string Name, string? ContactName, string? Email, string? Phone, string? Address, string? Tin,
    string? BankName, string? BankAccountNumber, int? PaymentTermsDays, string? Notes);

/// <summary>CRVA-99 vendors. TIN and bank account are encrypted at rest and returned masked; they are never written to logs or audit snapshots.</summary>
[ApiController]
[Route("api/vendors")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class VendorsController(DapperContext dapperContext, ITenantContext tenantContext, IEncryptionService encryption, IAuditService auditService) : ControllerBase
{
    public sealed class VendorRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string? ContactName { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Address { get; set; }
        public string? Tin { get; set; }
        public string? BankName { get; set; }
        public string? BankAccountNumber { get; set; }
        public int PaymentTermsDays { get; set; }
        public string? Notes { get; set; }
        public decimal OpenBalance { get; set; }
    }

    private const string Select = """
        SELECT v.id AS Id, v.name AS Name, v.contact_name AS ContactName, v.email AS Email, v.phone AS Phone, v.address AS Address,
               v.tin AS Tin, v.bank_name AS BankName, v.bank_account_number AS BankAccountNumber,
               v.payment_terms_days AS PaymentTermsDays, v.notes AS Notes,
               COALESCE((SELECT SUM(b.total_amount - b.amount_paid) FROM bills b
                         WHERE b.vendor_id = v.id AND b.is_deleted = false AND b.status IN ('open','partially_paid')), 0) AS OpenBalance
        FROM vendors v
        """;

    private object Shape(VendorRow v) => new
    {
        v.Id, v.Name, v.ContactName, v.Email, v.Phone, v.Address, v.BankName, v.PaymentTermsDays, v.Notes, v.OpenBalance,
        Tin = Mask(v.Tin), BankAccountNumber = Mask(v.BankAccountNumber),
    };

    private string? Mask(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        string plain;
        try { plain = encryption.Decrypt(cipher); } catch { return "••••"; }
        return plain.Length <= 4 ? "••••" : "••••" + plain[^4..];
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? search = null)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<VendorRow>(
            Select + " WHERE v.tenant_id = @TenantId AND v.is_deleted = false AND (@Search IS NULL OR v.name ILIKE @Search) ORDER BY v.name LIMIT 500",
            new { TenantId = tenantId, Search = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%" });
        return Ok(rows.Select(Shape));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        using var conn = dapperContext.CreateConnection();
        var v = await conn.QuerySingleOrDefaultAsync<VendorRow>(Select + " WHERE v.id = @Id AND v.tenant_id = @TenantId AND v.is_deleted = false", new { Id = id, TenantId = tenantId });
        return v is null ? NotFound() : Ok(Shape(v));
    }

    [HttpPost]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Create([FromBody] VendorRequest r)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (Validate(r) is { } error) return UnprocessableEntity(new { error });

        using var conn = dapperContext.CreateConnection();
        if (await NameTaken(conn, tenantId, r.Name.Trim(), null)) return Conflict(new { error = "A vendor with this name already exists." });
        var id = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO vendors (id, tenant_id, sub_account_id, name, contact_name, email, phone, address, tin, bank_name, bank_account_number, payment_terms_days, notes)
            VALUES (@Id, @TenantId, @SubAccountId, @Name, @ContactName, @Email, @Phone, @Address, @Tin, @BankName, @Bank, @Terms, @Notes)
            """,
            new
            {
                Id = id, TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId, Name = r.Name.Trim(), r.ContactName, r.Email, r.Phone, r.Address,
                Tin = Encrypt(r.Tin), r.BankName, Bank = Encrypt(r.BankAccountNumber), Terms = r.PaymentTermsDays ?? 30, r.Notes,
            });
        await auditService.LogAsync(new AuditEntry("vendor.created", "Vendor", id, AfterSnapshot: new { r.Name }));
        return CreatedAtAction(nameof(Get), new { id }, new { id });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Update(Guid id, [FromBody] VendorRequest r)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (Validate(r) is { } error) return UnprocessableEntity(new { error });

        using var conn = dapperContext.CreateConnection();
        if (await NameTaken(conn, tenantId, r.Name.Trim(), id)) return Conflict(new { error = "A vendor with this name already exists." });
        // TIN / bank number: null or blank keeps the stored value (the API only ever returns masked values).
        var n = await conn.ExecuteAsync(
            """
            UPDATE vendors SET name = @Name, contact_name = @ContactName, email = @Email, phone = @Phone, address = @Address,
                   tin = COALESCE(@Tin, tin), bank_name = @BankName, bank_account_number = COALESCE(@Bank, bank_account_number),
                   payment_terms_days = @Terms, notes = @Notes, updated_at = now()
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
            """,
            new { Id = id, TenantId = tenantId, Name = r.Name.Trim(), r.ContactName, r.Email, r.Phone, r.Address, Tin = Encrypt(r.Tin), r.BankName, Bank = Encrypt(r.BankAccountNumber), Terms = r.PaymentTermsDays ?? 30, r.Notes });
        if (n == 0) return NotFound();
        await auditService.LogAsync(new AuditEntry("vendor.updated", "Vendor", id));
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        using var conn = dapperContext.CreateConnection();
        var open = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM bills WHERE vendor_id = @Id AND tenant_id = @TenantId AND is_deleted = false AND status IN ('open','partially_paid')", new { Id = id, TenantId = tenantId });
        if (open > 0) return Conflict(new { error = "This vendor has open bills. Pay or void them before deleting the vendor." });
        var n = await conn.ExecuteAsync("UPDATE vendors SET is_deleted = true, deleted_at = now(), updated_at = now() WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false", new { Id = id, TenantId = tenantId });
        if (n == 0) return NotFound();
        await auditService.LogAsync(new AuditEntry("vendor.deleted", "Vendor", id));
        return NoContent();
    }

    private string? Encrypt(string? value) => string.IsNullOrWhiteSpace(value) ? null : encryption.Encrypt(value.Trim());

    private static string? Validate(VendorRequest r) =>
        string.IsNullOrWhiteSpace(r.Name) ? "Vendor name is required."
        : r.Name.Length > 200 ? "Vendor name is too long."
        : r.PaymentTermsDays is < 0 or > 365 ? "Payment terms must be 0–365 days."
        : r.Email is { Length: > 0 } e && !e.Contains('@') ? "Enter a valid email address."
        : null;

    private static Task<bool> NameTaken(System.Data.IDbConnection conn, Guid tenantId, string name, Guid? exceptId) =>
        conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM vendors WHERE tenant_id = @TenantId AND lower(name) = lower(@Name) AND is_deleted = false AND (@Except IS NULL OR id <> @Except))",
            new { TenantId = tenantId, Name = name, Except = exceptId });
}
