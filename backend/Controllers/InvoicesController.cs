using Coeurva.Api.Infrastructure;
using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.DTOs.Invoices;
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
    IPdfService pdfService,
    ICurrencyService currencyService,
    IConfiguration configuration,
    Infrastructure.DapperContext dapperContext,
    IEmailSendGuard? emailSendGuard = null) : ControllerBase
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

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = await invoiceRepository.GetByIdWithLinesAsync(id, tenantId, cancellationToken);
        if (invoice is null) return NotFound();

        var clientName = await GetClientNameAsync(invoice.ClientId, tenantId, cancellationToken);
        return Ok(MapToResponse(invoice, clientName));
    }

    [HttpGet("{id:guid}/public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublic(Guid id, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var row = await connection.QuerySingleOrDefaultAsync(
            new CommandDefinition(
                """
                SELECT i.id, i.invoice_number, i.status, i.currency, i.amount, i.due_date,
                       i.fx_rate_used, i.fx_rate_source, i.php_equivalent_total,
                       t.name AS business_name, t.contact_email AS business_email
                FROM invoices i
                LEFT JOIN tenants t ON t.id = i.tenant_id
                WHERE i.id = @Id AND i.is_deleted = false
                """,
                new { Id = id },
                cancellationToken: cancellationToken));

        if (row is null) return NotFound();

        var response = new PublicInvoiceResponse(
            row.id,
            row.invoice_number,
            row.status,
            row.currency,
            row.amount,
            row.due_date,
            row.business_name,
            row.business_email,
            row.fx_rate_used,
            row.fx_rate_source,
            row.php_equivalent_total);

        return Ok(response);
    }

    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> DownloadPdf(Guid id, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = await invoiceRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (invoice is null) return NotFound();

        var clientName = await GetClientNameAsync(invoice.ClientId, tenantId, cancellationToken);
        var pdfBytes = await pdfService.GenerateInvoicePdfAsync(id, tenantId, cancellationToken);

        var safeClientName = string.IsNullOrWhiteSpace(clientName) ? "client" : clientName.Replace(' ', '_');
        return File(pdfBytes, "application/pdf", $"{invoice.InvoiceNumber}_{safeClientName}.pdf");
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public async Task<IActionResult> Create(
        [FromBody] CreateInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");
        Guid? userId = Guid.TryParse(sub, out var parsedUserId) ? parsedUserId : null;

        var invoice = new Invoice
        {
            TenantId   = tenantId,
            ClientId   = request.ClientId,
            Currency   = request.Currency,
            TaxRate    = request.TaxRate,
            DiscountAmount = request.DiscountAmount,
            DueDate    = request.DueDate,
            Notes      = request.Notes,
            IssuedDate = DateTimeOffset.UtcNow,
            CreatedBy  = userId
        };

        if (!string.Equals(request.Currency, "PHP", StringComparison.OrdinalIgnoreCase))
        {
            var rates = await currencyService.GetLatestRatesAsync();
            rates.TryGetValue(request.Currency, out var liveRate);
            if (request.FxRateOverride is { } overrideRate and > 0)
            {
                // Invoice-scoped manual override; the live rate is kept alongside it.
                invoice.FxRateUsed = overrideRate;
                invoice.FxRateSource = "manual";
                invoice.FxRateLive = liveRate > 0 ? liveRate : null;
            }
            else if (liveRate > 0)
            {
                invoice.FxRateUsed = liveRate;
                invoice.FxRateSource = "live";
                invoice.FxRateLive = liveRate;
            }
        }

        var lines = request.Lines.Select(l => new InvoiceLineItem
        {
            Description = l.Description,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice
        }).ToList();

        var created = await invoiceRepository.InsertAsync(invoice, lines, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:         "invoice.created",
            EntityType:     "Invoice",
            EntityId:       created.Id,
            AfterSnapshot:  new { created.InvoiceNumber, created.Amount, created.IssuedDate }
        ), cancellationToken);

        var clientName = await GetClientNameAsync(created.ClientId, tenantId, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, MapToResponse(created, clientName));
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

        var lines = request.Lines.Select(l => new InvoiceLineItem
        {
            Description = l.Description,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice
        }).ToList();

        var success = await invoiceRepository.UpdateAsync(
            id, tenantId, request.ClientId, request.Currency, request.TaxRate, request.DiscountAmount,
            request.DueDate, request.Notes, lines, request.FxRateOverride, cancellationToken);

        if (!success)
            return UnprocessableEntity(new { error = "Only draft invoices can be edited." });

        await auditService.LogAsync(new AuditEntry(
            Action:         "invoice.updated",
            EntityType:     "Invoice",
            EntityId:       id,
            BeforeSnapshot: before,
            AfterSnapshot:  new { request.ClientId, request.Currency, request.TaxRate, request.DiscountAmount, request.DueDate, request.Notes }
        ), cancellationToken);

        return NoContent();
    }

    [HttpPost("{id:guid}/send")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Send(
        Guid id,
        [FromBody] SendInvoiceRequest? request,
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

        using var lookupConnection = dapperContext.CreateConnection();
        var contactEmail = await lookupConnection.ExecuteScalarAsync<string?>(
            """
            SELECT c.email
            FROM contacts c
            INNER JOIN invoices i ON i.client_id = c.id
            WHERE i.id = @InvoiceId
              AND i.tenant_id = @TenantId
              AND c.is_deleted = false
            """,
            new { InvoiceId = id, TenantId = tenantId });

        if (!IsValidEmail(contactEmail))
            return UnprocessableEntity(new { error = "Client email address is invalid or missing." });

        // Drop an accidental duplicate (double-click / retried request) before doing any work; an explicit resend goes through.
        var claimed = emailSendGuard is null || await emailSendGuard.TryClaimAsync(
            tenantId, EmailTypes.InvoiceDelivery, id.ToString(), contactEmail!, EmailSendGuard.DefaultWindow,
            force: request?.Resend == true, cancellationToken);
        if (!claimed)
            return Ok(new { sent = true, duplicate = true });

        try
        {
        var pdfBytes = await pdfService.GenerateInvoicePdfAsync(id, tenantId, cancellationToken);

        var businessName = tenantContext.Tenant?.Name ?? "Coeurva";
        var frontendUrl = configuration["FRONTEND_URL"]?.TrimEnd('/') ?? "https://app.coeurva.com";
        var payUrl = $"{frontendUrl}/pay/{id}";

        var personalMessageHtml = string.IsNullOrWhiteSpace(request?.Message)
            ? ""
            : $"<p>{System.Net.WebUtility.HtmlEncode(request.Message)}</p>";

        var html = $"""
            <div style="font-family: sans-serif; max-width: 560px; margin: 0 auto;">
                <h2>Invoice {invoice.InvoiceNumber}</h2>
                <p>{businessName} has sent you an invoice for <strong>{invoice.Currency} {invoice.Amount:N2}</strong>.</p>
                {personalMessageHtml}
                <p>Due date: {(invoice.DueDate is { } due ? due.ToString("MMM d, yyyy") : "On receipt")}</p>
                <p style="margin: 24px 0;">
                    <a href="{payUrl}" style="background:#111827;color:#ffffff;padding:12px 24px;border-radius:6px;text-decoration:none;font-weight:600;">View &amp; Pay</a>
                </p>
                <p>A copy of the invoice is attached as a PDF.</p>
            </div>
            """;

        await emailService.SendAsync(new EmailMessage(
            To:      contactEmail!,
            Subject: $"Invoice {invoice.InvoiceNumber} from {businessName}",
            HtmlBody: html,
            Attachments: [new EmailAttachment($"{invoice.InvoiceNumber}.pdf", pdfBytes, "application/pdf")]
        ), cancellationToken);
        }
        catch
        {
            // The email never went out, so a retry must not be mistaken for a duplicate.
            if (emailSendGuard is not null)
                await emailSendGuard.ReleaseAsync(tenantId, EmailTypes.InvoiceDelivery, id.ToString(), contactEmail!, CancellationToken.None);
            throw;
        }

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        await conn.ExecuteAsync(
            "UPDATE invoices SET status = 'sent', sent_at = NOW(), updated_at = NOW() WHERE id = @Id AND tenant_id = @TenantId",
            new { Id = id, TenantId = tenantId }, tx);

        await InvoiceStatusHistoryRecorder.RecordAsync(conn, tx, id, invoice.Status, "sent", userId, cancellationToken);

        await autoJournalService.GenerateInvoiceJournalAsync(id, userId, tx);

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:     "invoice.sent",
            EntityType: "Invoice",
            EntityId:   id
        ), cancellationToken);

        return Ok(new { sent = true });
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

    [HttpPatch("{id:guid}/reminders")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> UpdateReminders(
        Guid id,
        [FromBody] UpdateInvoiceRemindersRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var success = await invoiceRepository.SetRemindersDisabledAsync(id, tenantId, request.RemindersDisabled, cancellationToken);
        if (!success) return NotFound();

        await auditService.LogAsync(new AuditEntry(
            Action:     request.RemindersDisabled ? "invoice.reminders_disabled" : "invoice.reminders_enabled",
            EntityType: "Invoice",
            EntityId:   id
        ), cancellationToken);

        return NoContent();
    }

    [HttpPatch("{id:guid}/viewed")]
    [AllowAnonymous]
    public async Task<IActionResult> MarkViewed(Guid id, CancellationToken cancellationToken = default)
    {
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var updatedId = await conn.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(
                """
                UPDATE invoices
                SET status = 'viewed', viewed_at = NOW(), updated_at = NOW()
                WHERE id = @Id AND status = 'sent'
                RETURNING id
                """,
                new { Id = id }, tx, cancellationToken: cancellationToken));

        if (updatedId is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return NoContent();
        }

        await InvoiceStatusHistoryRecorder.RecordAsync(conn, tx, id, "sent", "viewed", null, cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return NoContent();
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

    private static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;

        try
        {
            return new System.Net.Mail.MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private async Task<string?> GetClientNameAsync(Guid? clientId, Guid tenantId, CancellationToken cancellationToken)
    {
        if (clientId is not { } id) return null;

        using var connection = dapperContext.CreateConnection();
        var contact = await connection.QuerySingleOrDefaultAsync(
            new CommandDefinition(
                "SELECT first_name, last_name FROM contacts WHERE id = @Id AND tenant_id = @TenantId",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));

        if (contact is null) return null;
        return $"{contact.first_name} {contact.last_name}".Trim();
    }

    private static InvoiceResponse MapToResponse(Invoice invoice, string? clientName = null) => new(
        invoice.Id,
        invoice.InvoiceNumber,
        invoice.ClientId ?? Guid.Empty,
        clientName,
        invoice.Status,
        invoice.Currency,
        invoice.Subtotal,
        invoice.TaxRate,
        invoice.TaxAmount,
        invoice.DiscountAmount,
        invoice.Amount,
        invoice.IssuedDate,
        invoice.DueDate,
        invoice.Notes,
        invoice.RemindersDisabled,
        invoice.LineItems.Select(l => new InvoiceLineItemResponse(l.Id, l.Description, l.Quantity, l.UnitPrice, l.Amount)).ToList(),
        invoice.CreatedAt,
        invoice.UpdatedAt,
        invoice.FxRateUsed,
        invoice.FxRateSource,
        invoice.PhpEquivalentTotal,
        invoice.FxRateLive,
        invoice.AmountPaid,
        invoice.OutstandingBalance);
}
