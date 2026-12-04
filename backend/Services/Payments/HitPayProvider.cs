using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Coeurva.Api.Services.Payments;

/// <summary>
/// HitPay (https://docs.hitpayapp.com). Uses the business's own API key (X-BUSINESS-API-KEY).
/// Verified against the docs: POST /v1/payment-requests, GET /v1/payment-requests/{id},
/// event-webhook signature = HMAC-SHA256(rawBody, webhookSalt) in the Hitpay-Signature header.
/// NOT documented by HitPay: the callback signature for the per-request "webhook" URL (the `hmac`
/// field), and the exact webhook body shape. So a webhook is only ever a *trigger*: state changes
/// come from GetStatusAsync, never from webhook content.
/// </summary>
public sealed class HitPayProvider(HttpClient http) : IPaymentProvider
{
    private const string ProductionBase = "https://api.hit-pay.com";
    private const string SandboxBase = "https://api.sandbox.hit-pay.com";

    public string Key => "hitpay";
    public string DisplayName => "HitPay";
    public bool SupportsCurrency(string currency) => string.Equals(currency, "PHP", StringComparison.OrdinalIgnoreCase);

    private static string Base(GatewayCredentials c) => c.Sandbox ? SandboxBase : ProductionBase;

    private static HttpRequestMessage Build(HttpMethod method, GatewayCredentials c, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, Base(c) + path);
        request.Headers.Add("X-BUSINESS-API-KEY", c.ApiKey);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new PaymentProviderException($"HitPay request failed ({(int)response.StatusCode}).", (int)response.StatusCode);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<CheckoutResult> CreateCheckoutAsync(
        GatewayCredentials credentials, CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["amount"] = request.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = request.Currency.ToUpperInvariant(),
            ["reference_number"] = request.InvoiceId.ToString(),
            ["purpose"] = $"Invoice {request.InvoiceNumber}",
            ["redirect_url"] = request.RedirectUrl,
            ["webhook"] = request.WebhookUrl,
            ["allow_repeated_payments"] = "false",
            ["metadata"] = new Dictionary<string, string>
            {
                ["invoiceId"] = request.InvoiceId.ToString(),
                ["tenantId"] = request.TenantId.ToString(),
            },
        };
        if (!string.IsNullOrWhiteSpace(request.CustomerName)) body["name"] = request.CustomerName;
        if (!string.IsNullOrWhiteSpace(request.CustomerEmail)) body["email"] = request.CustomerEmail;

        var json = await SendAsync(Build(HttpMethod.Post, credentials, "/v1/payment-requests", body), cancellationToken);
        var id = json.GetProperty("id").GetString();
        var url = json.GetProperty("url").GetString();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(url))
            throw new PaymentProviderException("HitPay returned no checkout URL.");
        return new CheckoutResult(id, url);
    }

    public async Task<ProviderPaymentStatus> GetStatusAsync(
        GatewayCredentials credentials, string providerPaymentId, CancellationToken cancellationToken = default)
    {
        var json = await SendAsync(
            Build(HttpMethod.Get, credentials, $"/v1/payment-requests/{Uri.EscapeDataString(providerPaymentId)}"), cancellationToken);

        // The money fact lives on the payments[] entries, not on the request status alone.
        if (json.TryGetProperty("payments", out var payments) && payments.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in payments.EnumerateArray())
            {
                var status = p.TryGetProperty("status", out var s) ? s.GetString() : null;
                if (status is "succeeded" or "succeeded_manually")
                {
                    var amount = p.TryGetProperty("amount", out var a) ? ParseAmount(a) : 0m;
                    var id = p.TryGetProperty("id", out var pid) ? pid.GetString() : null;
                    return new ProviderPaymentStatus(ProviderPaymentState.Paid, amount, id ?? providerPaymentId);
                }
            }
        }

        var requestStatus = json.TryGetProperty("status", out var rs) ? rs.GetString() : null;
        return requestStatus switch
        {
            "failed" => new ProviderPaymentStatus(ProviderPaymentState.Failed),
            "expired" => new ProviderPaymentStatus(ProviderPaymentState.Expired),
            "canceled" or "inactive" => new ProviderPaymentStatus(ProviderPaymentState.Cancelled),
            _ => new ProviderPaymentStatus(ProviderPaymentState.Pending),
        };
    }

    private static decimal ParseAmount(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDecimal(),
        JsonValueKind.String when decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
        _ => 0m,
    };

    public WebhookSignature VerifyWebhook(GatewayCredentials credentials, string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        // Event webhooks carry Hitpay-Signature = hex HMAC-SHA256(rawBody, endpointSalt).
        // Per-request callbacks carry an undocumented `hmac` field — we don't claim to verify that.
        if (!headers.TryGetValue("Hitpay-Signature", out var provided) || string.IsNullOrEmpty(credentials.Salt))
            return WebhookSignature.NotSigned;

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(credentials.Salt));
        var expected = Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody)));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided.Trim().ToLowerInvariant()))
            ? WebhookSignature.Valid
            : WebhookSignature.Invalid;
    }

    public IReadOnlyList<string> ExtractReferences(string rawBody, string? contentType)
    {
        var found = new List<string>();
        string[] keys = ["payment_request_id", "reference_number", "id"];

        if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true || rawBody.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                Collect(doc.RootElement, keys, found, depth: 0);
            }
            catch (JsonException) { /* not JSON — fall through to form parsing */ }
        }

        if (found.Count == 0)
        {
            var form = HttpUtility.ParseQueryString(rawBody);
            foreach (var k in keys)
                if (form[k] is { Length: > 0 } v) found.Add(v);
        }
        return found.Distinct().ToList();
    }

    private static void Collect(JsonElement el, string[] keys, List<string> found, int depth)
    {
        if (depth > 3 || el.ValueKind != JsonValueKind.Object) return;
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String && keys.Contains(prop.Name) && prop.Value.GetString() is { Length: > 0 } s)
                found.Add(s);
            else if (prop.Value.ValueKind == JsonValueKind.Object)
                Collect(prop.Value, keys, found, depth + 1);
        }
    }
}
