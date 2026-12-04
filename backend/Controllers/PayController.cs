using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>
/// Public payment-page endpoints (CRVA-77). No Supabase session: the invoice id in the
/// link is the capability. Every PayMongo call is made here — the secret key never reaches the browser.
/// </summary>
[ApiController]
[Route("api/pay")]
[AllowAnonymous]
public class PayController(
    DapperContext dapperContext,
    IPayMongoService payMongo,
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
                       NULLIF(TRIM(CONCAT(c.first_name, ' ', c.last_name)), '') AS client_name, t.contact_email AS business_email,
                       i.fx_rate_used, i.fx_rate_source, i.php_equivalent_total
                FROM invoices i
                LEFT JOIN tenants t  ON t.id = i.tenant_id
                LEFT JOIN contacts c ON c.id = i.client_id
                WHERE i.id = @Id AND i.is_deleted = false
                """,
                new { Id = invoiceId }, cancellationToken: ct));
    }

    [HttpGet("{invoiceId:guid}")]
    public async Task<IActionResult> GetSummary(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        var daysPastDue = invoice.Status == "overdue" && invoice.DueDate is { } due
            ? Math.Max(0, (int)(DateTime.UtcNow.Date - due.Date).TotalDays)
            : (int?)null;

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
            supportedMethods = new[] { "gcash", "maya", "card", "bank_transfer" },
        });
    }

    [HttpPost("{invoiceId:guid}/intent")]
    public async Task<IActionResult> CreateIntent(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        if (invoice.Status is not ("sent" or "viewed" or "overdue"))
            return Conflict(new { error = "This invoice can no longer be paid." });
        if (invoice.Currency != "PHP")
            return BadRequest(new { error = "Online payment supports PHP invoices only." });
        if (invoice.OutstandingBalance <= 0)
            return Conflict(new { error = "Nothing is outstanding on this invoice." });

        try
        {
            var intent = await payMongo.CreatePaymentIntentAsync(
                (long)Math.Round(invoice.OutstandingBalance * 100m, MidpointRounding.AwayFromZero),
                invoice.Currency,
                $"Invoice {invoice.InvoiceNumber}",
                new Dictionary<string, string>
                {
                    ["invoiceId"] = invoice.Id.ToString(),
                    ["tenantId"]  = invoice.TenantId.ToString(),
                },
                cancellationToken);

            return Ok(new { clientKey = intent.ClientKey, intentId = intent.Id });
        }
        catch (PayMongoException ex)
        {
            logger.LogError(ex, "PayMongo intent creation failed for invoice {InvoiceId}", invoiceId);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Payment could not be started. Please try again." });
        }
    }

    /// <summary>Status of an intent after the GCash/Maya redirect back to the payment page.</summary>
    [HttpGet("{invoiceId:guid}/intent/{intentId}")]
    public async Task<IActionResult> GetIntentStatus(Guid invoiceId, string intentId, CancellationToken cancellationToken)
    {
        try
        {
            var intent = await payMongo.RetrievePaymentIntentAsync(intentId, cancellationToken);
            if (intent.InvoiceId != invoiceId.ToString()) return NotFound();
            return Ok(new { status = intent.Status });
        }
        catch (PayMongoException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not check payment status." });
        }
    }

    public sealed record AttachRequest(string IntentId, string PaymentMethodId, string ClientKey, string ReturnUrl);

    [HttpPost("{invoiceId:guid}/attach")]
    public async Task<IActionResult> Attach(Guid invoiceId, [FromBody] AttachRequest request, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(invoiceId, cancellationToken);
        if (invoice is null || invoice.Status == "draft") return NotFound();

        try
        {
            // The intent must belong to this invoice: re-read it and compare the metadata we stamped.
            var intent = await payMongo.RetrievePaymentIntentAsync(request.IntentId, cancellationToken);
            if (intent.InvoiceId != invoiceId.ToString())
                return BadRequest(new { error = "Payment intent does not belong to this invoice." });

            var attached = await payMongo.AttachPaymentMethodAsync(
                request.IntentId, request.PaymentMethodId, request.ClientKey, request.ReturnUrl, cancellationToken);

            return Ok(new
            {
                status = attached.Status,
                nextAction = attached.NextActionRedirectUrl,
            });
        }
        catch (PayMongoException ex)
        {
            logger.LogWarning(ex, "PayMongo attach failed for invoice {InvoiceId}", invoiceId);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Payment was not completed. Please try again." });
        }
    }
}
