using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Bills;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Controllers;

public record BillLineRequest(string Description, string AccountCode, decimal Amount);
public record BillRequest(Guid VendorId, string BillNumber, DateOnly BillDate, DateOnly? DueDate, string? Currency, decimal? FxRate, string? Notes, List<BillLineRequest> Lines);
public record BillPaymentRequest(decimal Amount, DateOnly PaidAt, string? Method, string? Reference, string? CashAccountCode);
public record VoidBillRequest(string? Reason);

/// <summary>
/// CRVA-99 bills. Defaults for the open questions: Staff create/edit drafts only; Accountant+ approve, void and pay (OQ-106-2).
/// Status change and ledger posting always share one transaction.
/// </summary>
[ApiController]
[Route("api/bills")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class BillsController(DapperContext dapperContext, ITenantContext tenantContext, IBillService billService, IAuditService auditService) : ControllerBase
{
    private Guid? UserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;

    public sealed class BillListRow
    {
        public Guid Id { get; set; }
        public Guid VendorId { get; set; }
        public string VendorName { get; set; } = "";
        public string BillNumber { get; set; } = "";
        public DateTime BillDate { get; set; }
        public DateTime DueDate { get; set; }
        public string Currency { get; set; } = "PHP";
        public decimal TotalAmount { get; set; }
        public decimal AmountPaid { get; set; }
        public string Status { get; set; } = "";
    }

    private object Shape(BillListRow b)
    {
        var due = DateOnly.FromDateTime(b.DueDate);
        return new
        {
            b.Id, b.VendorId, b.VendorName, b.BillNumber, b.BillDate, b.DueDate, b.Currency, b.TotalAmount, b.AmountPaid,
            Outstanding = b.TotalAmount - b.AmountPaid, b.Status,
            IsOverdue = BillRules.IsOverdue(b.Status, due, DateOnly.FromDateTime(DateTime.UtcNow)),
        };
    }

    private const string ListSelect = """
        SELECT b.id AS Id, b.vendor_id AS VendorId, v.name AS VendorName, b.bill_number AS BillNumber, b.bill_date AS BillDate, b.due_date AS DueDate,
               b.currency AS Currency, b.total_amount AS TotalAmount, b.amount_paid AS AmountPaid, b.status AS Status
        FROM bills b JOIN vendors v ON v.id = b.vendor_id
        """;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status = null, [FromQuery] Guid? vendorId = null, [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var today = DateTime.UtcNow.Date;
        var overdueOnly = status == "overdue";
        var args = new { TenantId = tenantId, Status = overdueOnly || string.IsNullOrWhiteSpace(status) ? null : status, VendorId = vendorId, Overdue = overdueOnly,
                         Today = today, Search = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%", Take = pageSize, Skip = (page - 1) * pageSize };
        const string where = """
            WHERE b.tenant_id = @TenantId AND b.is_deleted = false
              AND (@Status IS NULL OR b.status = @Status)
              AND (@VendorId IS NULL OR b.vendor_id = @VendorId)
              AND (@Overdue = false OR (b.status IN ('open','partially_paid') AND b.due_date < @Today))
              AND (@Search IS NULL OR b.bill_number ILIKE @Search OR v.name ILIKE @Search)
            """;
        using var conn = dapperContext.CreateConnection();
        var total = await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM bills b JOIN vendors v ON v.id = b.vendor_id {where}", args);
        var rows = await conn.QueryAsync<BillListRow>($"{ListSelect} {where} ORDER BY b.due_date DESC, b.created_at DESC LIMIT @Take OFFSET @Skip", args);
        return Ok(new { items = rows.Select(Shape), total, page, pageSize });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        using var conn = dapperContext.CreateConnection();
        var bill = await conn.QuerySingleOrDefaultAsync<BillListRow>($"{ListSelect} WHERE b.id = @Id AND b.tenant_id = @TenantId AND b.is_deleted = false", new { Id = id, TenantId = tenantId });
        if (bill is null) return NotFound();
        var extra = await conn.QuerySingleAsync<(decimal Fx, string? Notes, DateTime? ApprovedAt, DateTime? VoidedAt, string? VoidReason)>(
            "SELECT fx_rate, notes, approved_at, voided_at, void_reason FROM bills WHERE id = @Id", new { Id = id });
        var lines = await conn.QueryAsync<(string Description, string AccountCode, decimal Amount)>(
            "SELECT description, account_code, amount FROM bill_line_items WHERE bill_id = @Id AND tenant_id = @TenantId ORDER BY sort_order", new { Id = id, TenantId = tenantId });
        var payments = await conn.QueryAsync<(Guid Id, decimal Amount, DateTime PaidAt, string Method, string? Reference, bool IsVoided)>(
            "SELECT id, amount, paid_at, method, reference, is_voided FROM bill_payments WHERE bill_id = @Id AND tenant_id = @TenantId ORDER BY paid_at, created_at", new { Id = id, TenantId = tenantId });
        return Ok(new
        {
            bill = Shape(bill), fxRate = extra.Fx, extra.Notes, extra.ApprovedAt, extra.VoidedAt, extra.VoidReason,
            lines = lines.Select(l => new { l.Description, l.AccountCode, l.Amount }),
            payments = payments.Select(p => new { p.Id, p.Amount, p.PaidAt, p.Method, p.Reference, p.IsVoided }),
        });
    }

    [HttpPost]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Create([FromBody] BillRequest r)
    {
        if (tenantContext.TenantId is not { } tenantId || UserId is not { } userId) return Unauthorized();
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
        var (id, error) = await SaveAsync(conn, tx, tenantId, userId, null, r);
        if (error is not null) return error;
        await tx.CommitAsync();
        await auditService.LogAsync(new AuditEntry("bill.created", "Bill", id, AfterSnapshot: new { r.BillNumber }));
        return CreatedAtAction(nameof(Get), new { id }, new { id });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Update(Guid id, [FromBody] BillRequest r)
    {
        if (tenantContext.TenantId is not { } tenantId || UserId is not { } userId) return Unauthorized();
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
        var status = await conn.ExecuteScalarAsync<string?>("SELECT status FROM bills WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false FOR UPDATE", new { Id = id, TenantId = tenantId }, tx);
        if (status is null) return NotFound();
        if (status != BillStatus.Draft) return Conflict(new { error = "Only draft bills can be edited. Void the bill and enter a new one." });
        var (_, error) = await SaveAsync(conn, tx, tenantId, userId, id, r);
        if (error is not null) return error;
        await tx.CommitAsync();
        await auditService.LogAsync(new AuditEntry("bill.updated", "Bill", id));
        return NoContent();
    }

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public Task<IActionResult> Approve(Guid id) =>
        RunAsync(id, "bill.approved", (tx, t, u) => billService.ApproveAsync(tx, t, id, u, HttpContext.RequestAborted));

    [HttpPost("{id:guid}/void")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public Task<IActionResult> Void(Guid id, [FromBody] VoidBillRequest? r) =>
        RunAsync(id, "bill.voided", (tx, t, u) => billService.VoidAsync(tx, t, id, u, r?.Reason, HttpContext.RequestAborted));

    [HttpPost("{id:guid}/payments")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public Task<IActionResult> Pay(Guid id, [FromBody] BillPaymentRequest r) =>
        RunAsync(id, "bill.payment_recorded", (tx, t, u) => billService.PayAsync(tx, t, id, u, r.Amount, r.PaidAt,
            string.IsNullOrWhiteSpace(r.Method) ? "bank_transfer" : r.Method.Trim(), r.Reference?.Trim(),
            string.IsNullOrWhiteSpace(r.CashAccountCode) ? "1010" : r.CashAccountCode.Trim(), HttpContext.RequestAborted), created: true);

    [HttpPost("{id:guid}/payments/{paymentId:guid}/void")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public Task<IActionResult> VoidPayment(Guid id, Guid paymentId) =>
        RunAsync(id, "bill.payment_voided", (tx, t, u) => billService.VoidPaymentAsync(tx, t, id, paymentId, u, HttpContext.RequestAborted));

    private async Task<IActionResult> RunAsync(Guid id, string auditAction, Func<NpgsqlTransaction, Guid, Guid, Task<BillResult>> action, bool created = false)
    {
        if (tenantContext.TenantId is not { } tenantId || UserId is not { } userId) return Unauthorized();
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
        var result = await action(tx, tenantId, userId);
        switch (result.Outcome)
        {
            case BillOutcome.NotFound: return NotFound();
            case BillOutcome.InvalidState: return Conflict(new { error = result.Error });
            case BillOutcome.Invalid: return UnprocessableEntity(new { error = result.Error });
        }
        await tx.CommitAsync();
        await auditService.LogAsync(new AuditEntry(auditAction, "Bill", id));
        return created ? StatusCode(201, new { id = result.Id }) : NoContent();
    }

    private async Task<(Guid Id, IActionResult? Error)> SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId, Guid userId, Guid? existingId, BillRequest r)
    {
        var lines = (r.Lines ?? []).Select(l => new BillLineDraft(l.Description?.Trim() ?? "", l.AccountCode?.Trim() ?? "", l.Amount)).ToList();
        var currency = (r.Currency ?? "PHP").Trim().ToUpperInvariant();
        var fx = currency == "PHP" ? 1m : r.FxRate ?? 0m;

        var vendor = await conn.QuerySingleOrDefaultAsync<(int Terms, bool Found)?>(
            "SELECT payment_terms_days, true FROM vendors WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false", new { Id = r.VendorId, TenantId = tenantId }, tx);
        if (vendor is null) return (default, UnprocessableEntity(new { error = "Choose a valid vendor." }));

        var due = r.DueDate ?? r.BillDate.AddDays(vendor.Value.Terms);
        var errors = BillRules.Validate(r.BillNumber, r.BillDate, due, currency, fx, lines);
        if (errors.Count > 0) return (default, UnprocessableEntity(new { error = errors[0], errors }));

        var codes = lines.Select(l => l.AccountCode).Distinct().ToArray();
        var valid = (await conn.QueryAsync<string>(
            "SELECT account_code FROM chart_of_accounts WHERE tenant_id = @TenantId AND is_deleted = false AND account_type IN ('expense','asset') AND account_code = ANY(@Codes)",
            new { TenantId = tenantId, Codes = codes }, tx)).ToHashSet();
        if (codes.FirstOrDefault(c => !valid.Contains(c)) is { } bad)
            return (default, UnprocessableEntity(new { error = $"Account {bad} is not an expense or asset account." }));

        var dup = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM bills WHERE tenant_id = @TenantId AND vendor_id = @VendorId AND lower(bill_number) = lower(@Number) AND is_deleted = false AND status <> 'void' AND (@Id IS NULL OR id <> @Id))",
            new { TenantId = tenantId, r.VendorId, Number = r.BillNumber.Trim(), Id = existingId }, tx);
        if (dup) return (default, Conflict(new { error = "This vendor already has a bill with that number." }));

        var id = existingId ?? Guid.NewGuid();
        var total = BillRules.Total(lines);
        var args = new { Id = id, TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId, r.VendorId, Number = r.BillNumber.Trim(), r.BillDate, DueDate = due, Currency = currency, Fx = fx, Total = total, r.Notes, UserId = userId };
        if (existingId is null)
            await conn.ExecuteAsync(
                """
                INSERT INTO bills (id, tenant_id, sub_account_id, vendor_id, bill_number, bill_date, due_date, currency, fx_rate, total_amount, notes, created_by)
                VALUES (@Id, @TenantId, @SubAccountId, @VendorId, @Number, @BillDate, @DueDate, @Currency, @Fx, @Total, @Notes, @UserId)
                """, args, tx);
        else
        {
            await conn.ExecuteAsync(
                "UPDATE bills SET vendor_id = @VendorId, bill_number = @Number, bill_date = @BillDate, due_date = @DueDate, currency = @Currency, fx_rate = @Fx, total_amount = @Total, notes = @Notes, updated_at = now() WHERE id = @Id AND tenant_id = @TenantId", args, tx);
            await conn.ExecuteAsync("DELETE FROM bill_line_items WHERE bill_id = @Id AND tenant_id = @TenantId", new { Id = id, TenantId = tenantId }, tx);
        }
        var order = 0;
        foreach (var l in lines)
            await conn.ExecuteAsync(
                "INSERT INTO bill_line_items (id, tenant_id, bill_id, description, account_code, amount, sort_order) VALUES (@Id, @TenantId, @BillId, @Description, @AccountCode, @Amount, @Order)",
                new { Id = Guid.NewGuid(), TenantId = tenantId, BillId = id, l.Description, l.AccountCode, Amount = Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero), Order = order++ }, tx);
        return (id, null);
    }
}
