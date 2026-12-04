using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services.Payments;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>
/// Public payment-page endpoints (CRVA-77). No Supabase session: the invoice id in the link is the
/// capability. Gateway-agnostic: the payer is sent to the hosted checkout of whichever gateway the
/// invoice's business has connected, and the money goes to that business's own account.
/// </summary>
[ApiController]
[Route("api/pay")]
[AllowAnonymous]
public class PayController(
    DapperContext dapperContext,
    IPaymentProviderRegistry registry,
    IGatewayCredentialStore credentialStore,
    IPaymentConfirmationService confirmation,
    IConfiguration configuration,
    ILogger<PayController> logger) : ControllerBase
{
    private sealed class PayableInvoice
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public string InvoiceNumber { get; set; } = "";
        public string Status { get; set; } = "";
        public string Currency { get; set; } = "PHP";
        public decimal Amount { get; set; }
        public decimal OutstandingBalance { get; set; }
        public DateTime? DueDate { get; set; }
        public string? BusinessName { get; set; }
        public string? LogoUrl { get; set; }
        public string? ClientName { get; set; }
        public string? ClientEmail { get; set; }
        public string? BusinessEmail { get; set; }
        public decimal? FxRateUsed { get; set; }
        public string? FxRateSource { get; set; }
        public long? PhpEquivalentTotal { get; set; }
    }

    private async Task<PayableInvoice?> LoadAsync(Guid invoiceId, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QuerySingleOrDefaultAsync<PayableInvoice>(
            new CommandDefinition(
                """
                SELECT i.id, i.tenant_id, i.invoice_number, i.status, i.currency, i.amount,
                       i.outstanding_balance, i.due_date,
                       t.name AS business_name, t.logo_url AS logo_url,
                       NULLIF(TRIM(CONCAT(c.first_name, ' ', c.last_name)), '') AS client_name,
                       c.email AS client_email,
                       t.contact_email AS business_email,
                       i.fx_rate_used, i.fx_rate_source, i.php_equivalent_total
                FROM invoices i
                LEFT JOIN tenants t  ON t.id = i.tenant_id
                LEFT JOIN contacts c ON c.id = i.client_id
                WHERE i.id = @Id AND i.is_deleted = false
                """,
                new { Id = invoiceId }, cancellationToken: ct));
    }

    /// <summary>Gateways this invoice can actually be paid through: connected, enabled, and supporting its currency.</summary>
    private async Task<List<IPaymentProvider>> UsableGatewaysAsync(PayableInvoice invoice, CancellationToken ct)
    {
        var usable = new List<IPaymentProvider>();
        foreach (var config in await credentialStore.ListAsync(invoice.TenantId, ct))
        {
            if (!config.IsEnabled || config.Credentials is null) continue;
            var provider = registry.Find(config.Provider);
            if (provider is not null && provider.SupportsCurrency(invoice.Currency)) usable.Add(provider);
        }
        return usable;
    }

    [HttpGet("{invoiceId:guid}")]
    public async Task<IActionResult> GetSummary(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        var daysPastDue = invoice.Status == "overdue" && invoice.DueDate is { } due
            ? Math.Max(0, (int)(DateTime.UtcNow.Date - due.Date).TotalDays)
            : (int?)null;

        var gateways = await UsableGatewaysAsync(invoice, cancellationToken);

        return Ok(new
        {
            invoice.Id,
            invoice.InvoiceNumber,
            invoice.Status,
            invoice.Currency,
            invoice.Amount,
            invoice.OutstandingBalance,
            invoice.DueDate,
            invoice.BusinessName,
            invoice.LogoUrl,
            invoice.ClientName,
            invoice.BusinessEmail,
            invoice.FxRateUsed,
            invoice.FxRateSource,
            invoice.PhpEquivalentTotal,
            daysPastDue,
            gateways = gateways.Select(g => new { key = g.Key, displayName = g.DisplayName }),
        });
    }

    public sealed record CheckoutBody(string? Provider);

    [HttpPost("{invoiceId:guid}/checkout")]
    public async Task<IActionResult> Checkout(Guid invoiceId, [FromBody] CheckoutBody? body, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        if (invoice.Status is not ("sent" or "viewed" or "overdue"))
            return Conflict(new { error = "This invoice can no longer be paid." });
        if (invoice.OutstandingBalance <= 0)
            return Conflict(new { error = "Nothing is outstanding on this invoice." });

        var gateways = await UsableGatewaysAsync(invoice, cancellationToken);
        var gateway = body?.Provider is { Length: > 0 } wanted
            ? gateways.FirstOrDefault(g => g.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            : gateways.FirstOrDefault();
        if (gateway is null)
            return BadRequest(new { error = "Online payment isn't available for this invoice. Please arrange payment directly with the business." });

        var credentials = (await credentialStore.GetAsync(invoice.TenantId, gateway.Key, cancellationToken))!.Credentials!;

        var appUrl = configuration["APP_URL"];
        var apiUrl = configuration["API_PUBLIC_URL"] ?? $"{Request.Scheme}://{Request.Host}";
        if (string.IsNullOrEmpty(appUrl))
        {
            logger.LogError("APP_URL is not configured; cannot build the checkout return URL.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Online payments are not configured." });
        }

        try
        {
            var checkout = await gateway.CreateCheckoutAsync(credentials,
                new CheckoutRequest(
                    invoice.Id, invoice.TenantId, invoice.InvoiceNumber, invoice.OutstandingBalance, invoice.Currency,
                    invoice.ClientName, invoice.ClientEmail,
                    RedirectUrl: $"{appUrl.TrimEnd('/')}/pay/{invoice.Id}",
                    WebhookUrl: $"{apiUrl.TrimEnd('/')}/api/webhooks/{gateway.Key}/{invoice.TenantId}"),
                cancellationToken);

            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO payment_attempts (id, tenant_id, invoice_id, provider, provider_payment_id, status, created_at, updated_at)
                VALUES (gen_random_uuid(), @t, @i, @p, @pid, 'pending', NOW(), NOW())
                """,
                new { t = invoice.TenantId, i = invoice.Id, p = gateway.Key, pid = checkout.ProviderPaymentId },
                cancellationToken: cancellationToken));

            return Ok(new { checkoutUrl = checkout.CheckoutUrl });
        }
        catch (PaymentProviderException ex)
        {
            logger.LogError(ex, "{Provider} checkout creation failed for invoice {InvoiceId}", gateway.Key, invoiceId);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Payment could not be started. Please try again." });
        }
    }

    /// <summary>
    /// Called by the page when the payer returns from checkout. Confirms with the gateway directly, so the
    /// invoice flips to Paid without waiting on (or trusting) a webhook.
    /// </summary>
    [HttpGet("{invoiceId:guid}/status")]
    public async Task<IActionResult> Status(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        string? outcome = null;
        var attempt = await confirmation.LatestPendingForInvoiceAsync(invoiceId, cancellationToken);
        if (attempt is not null)
        {
            try { outcome = (await confirmation.ConfirmAsync(attempt, cancellationToken)).ToString(); }
            catch (PaymentProviderException ex) { logger.LogWarning(ex, "Status confirmation failed for invoice {InvoiceId}", invoiceId); }
        }

        invoice = await LoadAsync(invoiceId, cancellationToken);
        return Ok(new { status = invoice!.Status, outcome });
    }
}
