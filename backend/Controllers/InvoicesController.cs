using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("invoices")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class InvoicesController(
    IInvoiceRepository invoiceRepository,
    IAuditService auditService,
    ITenantContext tenantContext,
    IEmailService emailService,
    IAutoJournalService autoJournalService,
    Infrastructure.DapperContext dapperContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoices = await invoiceRepository.GetAllAsync(tenantId, includeDeleted, cancellationToken);
        return Ok(invoices);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Create(
        [FromBody] CreateInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = new Invoice
        {
            TenantId      = tenantId,
            InvoiceNumber = request.InvoiceNumber,
            Amount        = request.Amount,
            IssuedDate    = request.IssuedDate
        };

        var created = await invoiceRepository.InsertAsync(invoice, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:         "invoice.created",
            EntityType:     "Invoice",
            EntityId:       created.Id,
            AfterSnapshot:  new { created.InvoiceNumber, created.Amount, created.IssuedDate }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, created);
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var existing = await invoiceRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (existing is null) return NotFound();

        var before = new { existing.InvoiceNumber, existing.Amount, existing.IssuedDate };

        await invoiceRepository.UpdateAsync(id, tenantId, request.InvoiceNumber, request.Amount, request.IssuedDate, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:         "invoice.updated",
            EntityType:     "Invoice",
            EntityId:       id,
            BeforeSnapshot: before,
            AfterSnapshot:  new { request.InvoiceNumber, request.Amount, request.IssuedDate }
        ), cancellationToken);

        return NoContent();
    }

    [HttpPost("{id:guid}/send")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Send(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var invoice = await invoiceRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (invoice is null) return NotFound();

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        await conn.ExecuteAsync(
            "UPDATE invoices SET status = 'sent', updated_at = NOW() WHERE id = @Id AND tenant_id = @TenantId",
            new { Id = id, TenantId = tenantId }, tx);

        await autoJournalService.GenerateInvoiceJournalAsync(id, userId, tx);

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:     "invoice.sent",
            EntityType: "Invoice",
            EntityId:   id
        ), cancellationToken);

        return NoContent();
    }

    [HttpPost("{id:guid}/send-reminder")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> SendReminder(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = await invoiceRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (invoice is null) return NotFound();

        using var connection = dapperContext.CreateConnection();
        var contactEmail = await connection.ExecuteScalarAsync<string?>(
            """
            SELECT c.email
            FROM contacts c
            INNER JOIN invoices i ON i.client_id = c.id
            WHERE i.id = @InvoiceId
              AND i.tenant_id = @TenantId
              AND c.is_deleted = false
            """,
            new { InvoiceId = id, TenantId = tenantId });

        if (string.IsNullOrWhiteSpace(contactEmail))
            return UnprocessableEntity(new { error = "No email address on file for this invoice's client." });

        var subject = $"Payment reminder: Invoice {invoice.InvoiceNumber} is overdue";
        var html = $"""
            <p>This is a friendly reminder that invoice <strong>{invoice.InvoiceNumber}</strong>
            for <strong>{invoice.Currency} {invoice.OutstandingBalance:N2}</strong> is now overdue.</p>
            <p>Please arrange payment at your earliest convenience.</p>
            <p>If you have already settled this invoice, please disregard this message.</p>
            """;

        await emailService.SendAsync(new EmailMessage(
            To:      contactEmail,
            Subject: subject,
            HtmlBody: html
        ), cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:     "invoice.reminder_sent",
            EntityType: "Invoice",
            EntityId:   id
        ), cancellationToken);

        return Ok(new { sent = true });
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

        await invoiceRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        return NoContent();
    }
}

public record CreateInvoiceRequest(string InvoiceNumber, decimal Amount, DateTimeOffset IssuedDate);
public record UpdateInvoiceRequest(string InvoiceNumber, decimal Amount, DateTimeOffset IssuedDate);
