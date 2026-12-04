using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Coeurva.Api.Services.Payments;

/// <summary>
/// Xendit via the Payment Sessions API (Xendit's current replacement for the legacy Invoice API).
/// Verified against the docs: POST /sessions (mode PAYMENT_LINK, session_type PAY, country PH),
/// GET /sessions/{id} (status ACTIVE|COMPLETED|EXPIRED|CANCELED, payment_id once paid),
/// GET /v3/payments/{id} with header api-version 2024-11-11 (status SUCCEEDED; request_amount, captures[].capture_amount).
/// Test vs live is decided by the secret key; the host is the same.
/// NOT verified by the docs: whether session webhooks authenticate with x-callback-token or Basic auth.
/// So webhooks are only ever a trigger (see PaymentConfirmationService) — the status always comes from the API.
/// Xendit webhooks are registered once per account in their dashboard (no per-request URL), so the page's
/// return-from-checkout confirmation is the primary path and the webhook is a backup.
/// </summary>
public sealed class XenditProvider(HttpClient http) : IPaymentProvider
{
    private const string Base = "https://api.xendit.co";
    private const string PaymentsApiVersion = "2024-11-11";

    public string Key => "xendit";
    public string DisplayName => "Xendit";
    public bool SupportsCurrency(string currency) => string.Equals(currency, "PHP", StringComparison.OrdinalIgnoreCase);

    public GatewayUiHints UiHints { get; } = new(
        ApiKeyLabel: "Secret API key",
        SecretLabel: "Webhook verification token (optional)",
        SupportsSandboxToggle: false,
        WebhookSetupNote: "In the Xendit dashboard (Settings → Developers → Webhooks) set the Payment Session webhook URL to the address below. " +
                          "Test or live mode is decided by the key you paste.");

    private static HttpRequestMessage Build(HttpMethod method, GatewayCredentials c, string path, object? body = null, bool paymentsApi = false)
    {
        var request = new HttpRequestMessage(method, Base + path);
        // Basic auth: secret key as username, empty password.
        request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(c.ApiKey + ":")));
        if (paymentsApi) request.Headers.Add("api-version", PaymentsApiVersion);
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new PaymentProviderException($"Xendit request failed ({(int)response.StatusCode}).", (int)response.StatusCode);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string WithQuery(string url, string key, string value) =>
        url + (url.Contains('?') ? "&" : "?") + $"{key}={Uri.EscapeDataString(value)}";

    public async Task<CheckoutResult> CreateCheckoutAsync(
        GatewayCredentials credentials, CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object?>
        {
            // A payer can retry, creating several sessions for one invoice — make each reference unique,
            // keeping the invoice id as a parseable prefix.
            ["reference_id"] = $"{request.InvoiceId}_{Guid.NewGuid():N}"[..45],
            ["session_type"] = "PAY",
            ["mode"] = "PAYMENT_LINK",
            ["country"] = "PH",
            ["currency"] = request.Currency.ToUpperInvariant(),
            ["amount"] = decimal.Round(request.Amount, 2),
            ["description"] = $"Invoice {request.InvoiceNumber}",
            ["success_return_url"] = WithQuery(request.RedirectUrl, "payment", "returned"),
            ["cancel_return_url"] = WithQuery(request.RedirectUrl, "payment", "cancelled"),
            ["metadata"] = new Dictionary<string, string>
            {
                ["invoiceId"] = request.InvoiceId.ToString(),
                ["tenantId"] = request.TenantId.ToString(),
            },
        };

        var json = await SendAsync(Build(HttpMethod.Post, credentials, "/sessions", body), cancellationToken);
        var id = json.TryGetProperty("payment_session_id", out var i) ? i.GetString() : null;
        var url = json.TryGetProperty("payment_link_url", out var u) ? u.GetString() : null;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(url))
            throw new PaymentProviderException("Xendit returned no payment link.");
        return new CheckoutResult(id, url);
    }

    public async Task<ProviderPaymentStatus> GetStatusAsync(
        GatewayCredentials credentials, string providerPaymentId, CancellationToken cancellationToken = default)
    {
        var session = await SendAsync(
            Build(HttpMethod.Get, credentials, $"/sessions/{Uri.EscapeDataString(providerPaymentId)}"), cancellationToken);

        var status = session.TryGetProperty("status", out var s) ? s.GetString() : null;
        switch (status)
        {
            case "EXPIRED": return new ProviderPaymentStatus(ProviderPaymentState.Expired);
            case "CANCELED": return new ProviderPaymentStatus(ProviderPaymentState.Cancelled);
            case "COMPLETED": break;
            default: return new ProviderPaymentStatus(ProviderPaymentState.Pending);
        }

        // A "COMPLETED" session alone never books money: the underlying payment must be SUCCEEDED.
        var paymentId = session.TryGetProperty("payment_id", out var pid) && pid.ValueKind == JsonValueKind.String ? pid.GetString() : null;
        if (string.IsNullOrEmpty(paymentId))
            return new ProviderPaymentStatus(ProviderPaymentState.Pending);

        var payment = await SendAsync(
            Build(HttpMethod.Get, credentials, $"/v3/payments/{Uri.EscapeDataString(paymentId)}", paymentsApi: true), cancellationToken);

        var paymentStatus = payment.TryGetProperty("status", out var ps) ? ps.GetString() : null;
        switch (paymentStatus)
        {
            case "SUCCEEDED":
                return new ProviderPaymentStatus(ProviderPaymentState.Paid, PaidAmount(payment), paymentId);
            case "FAILED":
                return new ProviderPaymentStatus(ProviderPaymentState.Failed);
            case "CANCELED":
                return new ProviderPaymentStatus(ProviderPaymentState.Cancelled);
            case "EXPIRED":
                return new ProviderPaymentStatus(ProviderPaymentState.Expired);
            default:
                return new ProviderPaymentStatus(ProviderPaymentState.Pending); // PENDING / AUTHORIZED
        }
    }

    /// <summary>Captured amounts when present, otherwise the requested amount of a SUCCEEDED payment.</summary>
    private static decimal PaidAmount(JsonElement payment)
    {
        if (payment.TryGetProperty("captures", out var captures) && captures.ValueKind == JsonValueKind.Array)
        {
            var total = captures.EnumerateArray()
                .Where(c => c.TryGetProperty("capture_amount", out _))
                .Sum(c => Number(c.GetProperty("capture_amount")));
            if (total > 0) return total;
        }
        return payment.TryGetProperty("request_amount", out var ra) ? Number(ra) : 0m;
    }

    private static decimal Number(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDecimal(),
        JsonValueKind.String when decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
        _ => 0m,
    };

    public WebhookSignature VerifyWebhook(GatewayCredentials credentials, string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        // Xendit's general webhooks carry x-callback-token (a dashboard token). Whether Payment Session webhooks do
        // is not confirmed by the docs, so only judge when we have both a token configured and the header present.
        if (string.IsNullOrEmpty(credentials.Salt) || !headers.TryGetValue("x-callback-token", out var provided))
            return WebhookSignature.NotSigned;

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(credentials.Salt), Encoding.UTF8.GetBytes(provided.Trim()))
            ? WebhookSignature.Valid
            : WebhookSignature.Invalid;
    }

    public IReadOnlyList<string> ExtractReferences(string rawBody, string? contentType)
    {
        var found = WebhookReferenceReader.Read(rawBody, contentType, ["payment_session_id", "reference_id", "payment_id"]);

        // Our reference_id is "{invoiceId}_{random}" — also offer the bare invoice id for the lookup.
        foreach (var r in found.ToList())
        {
            var prefix = r.Split('_', 2)[0];
            if (Guid.TryParse(prefix, out _)) found.Add(prefix);
        }
        return found.Distinct().ToList();
    }
}
