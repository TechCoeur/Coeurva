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
