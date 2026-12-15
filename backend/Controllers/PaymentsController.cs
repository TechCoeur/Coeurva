using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("payments")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class PaymentsController(
    IPaymentRepository paymentRepository,
    IAuditService auditService,
    ITenantContext tenantContext,
    IAutoJournalService autoJournalService,
    IPaymentRecorder paymentRecorder,
    DapperContext dapperContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var payments = await paymentRepository.GetAllAsync(tenantId, includeDeleted, cancellationToken);
        return Ok(payments);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public async Task<IActionResult> Record(
        [FromBody] RecordPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var payment = new Payment
        {
            TenantId        = tenantId,
            ReferenceNumber = request.ReferenceNumber,
            Amount          = request.Amount,
            PaidAt          = request.PaidAt,
            InvoiceId       = request.InvoiceId,
            FxRate          = request.FxRate ?? 1m,
            ForeignAmount   = request.ForeignAmount ?? 0m
        };

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        payment.SubAccountId = tenantContext.ActiveSubAccountId;

        await conn.ExecuteAsync(
            """
            INSERT INTO payments
                (id, tenant_id, sub_account_id, reference_number, amount, paid_at,
                 invoice_id, fx_rate, foreign_amount, is_deleted, created_at, updated_at)
            VALUES
                (@Id, @TenantId, @SubAccountId, @ReferenceNumber, @Amount, @PaidAt,
                 @InvoiceId, @FxRate, @ForeignAmount, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                payment.Id,
                payment.TenantId,
                payment.SubAccountId,
                payment.ReferenceNumber,
                payment.Amount,
                payment.PaidAt,
                payment.InvoiceId,
                payment.FxRate,
                payment.ForeignAmount,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            },
            tx);

        await autoJournalService.GeneratePaymentJournalAsync(payment.Id, userId, tx);

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.recorded",
            EntityType:    "Payment",
            EntityId:      payment.Id,
            AfterSnapshot: new { payment.ReferenceNumber, payment.Amount, payment.PaidAt }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, payment);
    }

    /// <summary>Record an offline payment (cash / cheque / bank transfer) against an invoice (CRVA-80).</summary>
    [HttpPost("/invoices/{invoiceId:guid}/payments")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public async Task<IActionResult> RecordOffline(
        Guid invoiceId,
        [FromBody] RecordOfflinePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var method = request.Method?.Trim().ToLowerInvariant();
        if (method is not ("cash" or "cheque" or "bank_transfer"))
            return BadRequest(new { error = "Method must be one of: cash, cheque, bank_transfer." });

        if (method == "cheque" && string.IsNullOrWhiteSpace(request.ReferenceNumber))
            return BadRequest(new { error = "A reference number is required for cheque payments." });

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        // Tenant guard: the invoice must belong to the caller's tenant.
        var owned = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM invoices WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false)",
            new { Id = invoiceId, TenantId = tenantId }, tx);
        if (!owned) return NotFound();

        var result = await paymentRecorder.RecordAsync(
            tx,
            new RecordPaymentCommand(
                invoiceId, request.Amount, "offline", method, request.PaymentDate,
                request.ReferenceNumber, request.Notes, userId),
            cancellationToken);

        if (result.Outcome != RecordPaymentOutcome.Recorded)
        {
            await tx.RollbackAsync(cancellationToken);
            return result.Outcome == RecordPaymentOutcome.InvoiceNotFound
                ? NotFound()
                : BadRequest(new { error = result.Error });
        }

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.recorded",
            EntityType:    "Payment",
            EntityId:      result.PaymentId!.Value,
            AfterSnapshot: new { invoiceId, request.Amount, Method = method, request.ReferenceNumber, request.PaymentDate, PaymentType = "offline" }
        ), cancellationToken);

        return Ok(new
        {
            paymentId          = result.PaymentId,
            invoiceId,
            status             = result.InvoiceStatus,
            amountPaid         = result.AmountPaid,
            outstandingBalance = result.OutstandingBalance,
        });
    }

    /// <summary>Payment history for an invoice: online + offline, with a running balance.</summary>
    [HttpGet("/invoices/{invoiceId:guid}/payments")]
    public async Task<IActionResult> ListForInvoice(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        using var conn = dapperContext.CreateConnection();
        var rows = (await conn.QueryAsync<PaymentHistoryRow>(
            new CommandDefinition(
                """
                SELECT p.id, p.paid_at AS PaidAt, p.payment_type AS PaymentType, p.method AS Method,
                       p.amount AS Amount, p.reference_number AS ReferenceNumber, p.recorded_by AS RecordedBy,
                       COALESCE(NULLIF(u.full_name, ''), u.email) AS RecordedByName
                FROM payments p
                JOIN invoices i ON i.id = p.invoice_id
                LEFT JOIN users u ON u.id = p.recorded_by
                WHERE p.invoice_id = @InvoiceId AND i.tenant_id = @TenantId AND p.is_deleted = false
                ORDER BY p.paid_at ASC, p.created_at ASC
                """,
                new { InvoiceId = invoiceId, TenantId = tenantId },
                cancellationToken: cancellationToken))).ToList();

        var total = await conn.ExecuteScalarAsync<decimal?>(
            new CommandDefinition(
                "SELECT amount FROM invoices WHERE id = @Id AND tenant_id = @TenantId",
                new { Id = invoiceId, TenantId = tenantId }, cancellationToken: cancellationToken));
        if (total is null) return NotFound();

        var running = total.Value;
        return Ok(rows.Select(r =>
        {
            running -= r.Amount;
            return new
            {
                r.Id, r.PaidAt, r.PaymentType, r.Method, r.Amount, r.ReferenceNumber,
                r.RecordedBy, r.RecordedByName, runningBalance = running,
            };
        }));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> SoftDelete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        await paymentRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        return NoContent();
    }
}

public record RecordPaymentRequest(
    string ReferenceNumber,
    decimal Amount,
    DateTimeOffset PaidAt,
    Guid? InvoiceId = null,
    decimal? FxRate = null,
    decimal? ForeignAmount = null);

public record RecordOfflinePaymentRequest(
    decimal Amount,
    string? Method,
    DateTimeOffset PaymentDate,
    string? ReferenceNumber = null,
    string? Notes = null);

public sealed class PaymentHistoryRow
{
    public Guid Id { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public string PaymentType { get; set; } = "offline";
    public string? Method { get; set; }
    public decimal Amount { get; set; }
    public string? ReferenceNumber { get; set; }
    public Guid? RecordedBy { get; set; }
    public string? RecordedByName { get; set; }
}
