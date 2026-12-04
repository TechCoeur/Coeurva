using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coeurva.Api.Services;

public sealed record PaymentIntentDto(string Id, string ClientKey, string Status, long Amount, string Currency, string? NextActionRedirectUrl = null, string? InvoiceId = null);
public sealed record AttachedIntentDto(string Id, string Status, string? NextActionRedirectUrl);

public interface IPayMongoService
{
    /// <param name="amount">Centavos.</param>
    Task<PaymentIntentDto> CreatePaymentIntentAsync(
        long amount, string currency, string description, Dictionary<string, string> metadata,
        CancellationToken cancellationToken = default);

    Task<AttachedIntentDto> AttachPaymentMethodAsync(
        string intentId, string methodId, string clientKey, string returnUrl,
        CancellationToken cancellationToken = default);

    Task<PaymentIntentDto> RetrievePaymentIntentAsync(string id, CancellationToken cancellationToken = default);
}

public class PayMongoException(string message, int? statusCode = null) : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
}

/// <summary>
/// Thin wrapper over the PayMongo REST API. Server-side only: the secret key
/// (PAYMONGO_SECRET_KEY) never leaves the API. All amounts are centavos.
/// </summary>
public sealed class PayMongoService(HttpClient http, IConfiguration configuration) : IPayMongoService
{
    private const string BaseUrl = "https://api.paymongo.com/v1/";

    private HttpRequestMessage Build(HttpMethod method, string path, object? body = null)
    {
        var secret = configuration["PAYMONGO_SECRET_KEY"];
        if (string.IsNullOrEmpty(secret))
            throw new PayMongoException("PAYMONGO_SECRET_KEY is not configured.");

        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(secret + ":")));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new PayMongoException($"PayMongo request failed ({(int)response.StatusCode}).", (int)response.StatusCode);
        return JsonDocument.Parse(text).RootElement.GetProperty("data").Clone();
    }

    private static PaymentIntentDto MapIntent(JsonElement data)
    {
        var a = data.GetProperty("attributes");
        string? redirect = null;
        if (a.TryGetProperty("next_action", out var na) && na.ValueKind == JsonValueKind.Object &&
            na.TryGetProperty("redirect", out var r) && r.TryGetProperty("url", out var u))
            redirect = u.GetString();
        return new PaymentIntentDto(
            data.GetProperty("id").GetString()!,
            a.TryGetProperty("client_key", out var ck) ? ck.GetString() ?? "" : "",
            a.GetProperty("status").GetString() ?? "",
            a.GetProperty("amount").GetInt64(),
            a.GetProperty("currency").GetString() ?? "PHP",
            redirect,
            a.TryGetProperty("metadata", out var md) && md.ValueKind == JsonValueKind.Object &&
                md.TryGetProperty("invoiceId", out var iid) ? iid.GetString() : null);
    }

    public async Task<PaymentIntentDto> CreatePaymentIntentAsync(
        long amount, string currency, string description, Dictionary<string, string> metadata,
        CancellationToken cancellationToken = default)
    {
        var body = new
        {
            data = new
            {
                attributes = new
                {
                    amount,
                    currency,
                    description,
                    payment_method_allowed = new[] { "gcash", "paymaya", "card", "dob", "brankas_bdo" },
                    capture_type = "automatic",
                    metadata,
                },
            },
        };
        return MapIntent(await SendAsync(Build(HttpMethod.Post, "payment_intents", body), cancellationToken));
    }

    public async Task<AttachedIntentDto> AttachPaymentMethodAsync(
        string intentId, string methodId, string clientKey, string returnUrl,
        CancellationToken cancellationToken = default)
    {
        var body = new { data = new { attributes = new { payment_method = methodId, client_key = clientKey, return_url = returnUrl } } };
        var dto = MapIntent(await SendAsync(Build(HttpMethod.Post, $"payment_intents/{Uri.EscapeDataString(intentId)}/attach", body), cancellationToken));
        return new AttachedIntentDto(dto.Id, dto.Status, dto.NextActionRedirectUrl);
    }

    public async Task<PaymentIntentDto> RetrievePaymentIntentAsync(string id, CancellationToken cancellationToken = default) =>
        MapIntent(await SendAsync(Build(HttpMethod.Get, $"payment_intents/{Uri.EscapeDataString(id)}"), cancellationToken));
}
