namespace Coeurva.Api.Services.Payments;

/// <summary>A business's own credentials for one gateway account (decrypted, in memory only).</summary>
public sealed record GatewayCredentials(string ApiKey, string? Salt, bool Sandbox);

public sealed record CheckoutRequest(
    Guid InvoiceId,
    Guid TenantId,
    string InvoiceNumber,
    decimal Amount,
    string Currency,
    string? CustomerName,
    string? CustomerEmail,
    string RedirectUrl,
    string WebhookUrl);

public sealed record CheckoutResult(string ProviderPaymentId, string CheckoutUrl);

public enum ProviderPaymentState { Pending, Paid, Failed, Expired, Cancelled }

/// <summary>Authoritative payment state, always read from the gateway's API with the business's own credentials.</summary>
public sealed record ProviderPaymentStatus(
    ProviderPaymentState State,
    decimal AmountPaid = 0m,
    string? ProviderPaymentId = null);

public enum WebhookSignature { Valid, Invalid, NotSigned }

/// <summary>What the settings screen should ask a business for, per gateway.</summary>
public sealed record GatewayUiHints(
    string ApiKeyLabel,
    string? SecretLabel,          // second credential (webhook salt/token), null = not used
    bool SupportsSandboxToggle,   // false when test vs live is decided by the key itself
    string? WebhookSetupNote);    // non-null = the business must register our webhook URL in their gateway dashboard

public class PaymentProviderException(string message, int? statusCode = null) : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
}

/// <summary>
/// One payment gateway (HitPay, Xendit, …). Implementations are stateless: credentials come
/// from the business that owns the invoice, so money always lands in that business's own account.
/// Adding a gateway = implement this interface and register it; nothing else changes.
/// </summary>
public interface IPaymentProvider
{
    string Key { get; }                              // stable id stored in the DB: "hitpay", "xendit", …
    string DisplayName { get; }
    bool SupportsCurrency(string currency);
    GatewayUiHints UiHints { get; }

    /// <summary>Creates a hosted checkout the payer is redirected to. Card details never touch Coeurva.</summary>
    Task<CheckoutResult> CreateCheckoutAsync(GatewayCredentials credentials, CheckoutRequest request, CancellationToken cancellationToken = default);

    Task<ProviderPaymentStatus> GetStatusAsync(GatewayCredentials credentials, string providerPaymentId, CancellationToken cancellationToken = default);

    /// <summary>Checks the gateway's webhook signature where the gateway provides one.</summary>
    WebhookSignature VerifyWebhook(GatewayCredentials credentials, string rawBody, IReadOnlyDictionary<string, string> headers);

    /// <summary>Identifiers in a webhook body that could name our payment (provider payment id or our reference).</summary>
    IReadOnlyList<string> ExtractReferences(string rawBody, string? contentType);
}

public interface IPaymentProviderRegistry
{
    IPaymentProvider? Find(string key);
    IReadOnlyList<IPaymentProvider> All { get; }
}

public sealed class PaymentProviderRegistry(IEnumerable<IPaymentProvider> providers) : IPaymentProviderRegistry
{
    private readonly Dictionary<string, IPaymentProvider> _byKey =
        providers.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    public IPaymentProvider? Find(string key) => _byKey.GetValueOrDefault(key);
    public IReadOnlyList<IPaymentProvider> All => [.. _byKey.Values];
}
