using System.Security.Cryptography;
using System.Text;

namespace Coeurva.Api.Services.Billing;

public sealed record SubscriptionState(
    string PlanTier, string Status, DateTime? CurrentPeriodEnd, bool CancelAtPeriodEnd, DateTime? PastDueSince, DateTime? LastEventAt);

public sealed record BillingEvent(string EventId, string Type, string? PlanTier, DateTime OccurredAt, DateTime? PeriodEnd);

public enum EventOutcome { Applied, Ignored, Stale }

public sealed record PlanInfo(string Tier, string Name, decimal? PriceMonthlyPhp, string[] Features);

/// <summary>
/// Provider-independent subscription rules (CRVA-100). Pricing is NOT decided (OQ-B2), so prices are null until finance
/// signs off; tiers and the feature matrix are the proposed defaults. Gating is computed from state at read time, so a
/// lapsed or past-due subscription downgrades access without any job and never touches data.
/// </summary>
public static class BillingRules
{
    public const int DefaultGraceDays = 7; // OQ-B3 default

    public static readonly IReadOnlyList<PlanInfo> Plans =
    [
        new("free", "Free", 0m, ["Invoices & payments", "Core reports"]),
        new("starter", "Starter", null, ["Everything in Free", "Vendor bills & AP aging", "BIR tax summaries"]),
        new("pro", "Pro", null, ["Everything in Starter", "AI Analysis", "Priority support"]),
        new("business", "Business", null, ["Everything in Pro", "Multiple sub-accounts"]),
        new("enterprise", "Enterprise", null, ["Everything in Business", "Custom terms"]),
    ];

    private static readonly string[] Order = ["free", "starter", "pro", "business", "enterprise"];

    public static bool IsKnownTier(string? tier) => tier is not null && Order.Contains(tier.Trim().ToLowerInvariant());
    public static int Rank(string tier) => Math.Max(0, Array.IndexOf(Order, tier.Trim().ToLowerInvariant()));

    private static readonly Dictionary<string, string> MinimumTier = new() { ["ai_analysis"] = "pro" };

    public static bool TierIncludes(string tier, string feature) =>
        !MinimumTier.TryGetValue(feature, out var min) || Rank(tier) >= Rank(min);

    /// <summary>The tier the tenant is entitled to right now from the subscription alone (ignores admin override).</summary>
    public static string SubscriptionTier(SubscriptionState s, DateTime nowUtc, int graceDays = DefaultGraceDays)
    {
        var tier = (s.PlanTier ?? "free").Trim().ToLowerInvariant();
        if (!IsKnownTier(tier)) return "free";
        if (s.Status == "cancelled") return "free";
        if (s.CancelAtPeriodEnd && s.CurrentPeriodEnd is { } end && nowUtc >= end) return "free";
        if (s.Status == "past_due" && s.PastDueSince is { } since && nowUtc >= since.AddDays(graceDays)) return "free";
        return tier;
    }

    /// <summary>Admin override (unexpired) wins over the subscription (AC-B-5).</summary>
    public static string EffectiveTier(SubscriptionState s, string? overrideTier, DateTime? overrideExpiresAt, DateTime nowUtc, int graceDays = DefaultGraceDays) =>
        overrideTier is { Length: > 0 } o && IsKnownTier(o) && (overrideExpiresAt is null || overrideExpiresAt > nowUtc)
            ? o.Trim().ToLowerInvariant()
            : SubscriptionTier(s, nowUtc, graceDays);

    public static DateTime? GraceEndsAt(SubscriptionState s, int graceDays = DefaultGraceDays) =>
        s.Status == "past_due" && s.PastDueSince is { } since ? since.AddDays(graceDays) : null;

    /// <summary>
    /// Applies one provider event. Idempotency by event id is handled by the caller (unique ledger); this handles ordering:
    /// an event older than the last applied one is stale and changes nothing.
    /// </summary>
    public static (SubscriptionState State, EventOutcome Outcome) Apply(SubscriptionState s, BillingEvent e)
    {
        if (s.LastEventAt is { } last && e.OccurredAt < last) return (s, EventOutcome.Stale);
        var next = e.Type switch
        {
            "payment_succeeded" when IsKnownTier(e.PlanTier) => s with
            {
                PlanTier = e.PlanTier!.Trim().ToLowerInvariant(), Status = "active", PastDueSince = null, CancelAtPeriodEnd = false,
                CurrentPeriodEnd = e.PeriodEnd ?? s.CurrentPeriodEnd,
            },
            "payment_failed" => s with { Status = "past_due", PastDueSince = s.PastDueSince ?? e.OccurredAt },
            "subscription_cancelled" => s with { Status = "cancelled", CancelAtPeriodEnd = false },
            _ => null,
        };
        return next is null ? (s, EventOutcome.Ignored) : (next with { LastEventAt = e.OccurredAt }, EventOutcome.Applied);
    }

    /// <summary>HMAC-SHA256 hex signature check (constant time). Providers differ in header format; the adapter extracts the hex digest.</summary>
    public static bool VerifySignature(string secret, string body, string? signatureHex)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(signatureHex)) return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        byte[] given;
        try { given = Convert.FromHexString(signatureHex.Trim()); } catch (FormatException) { return false; }
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    /// <summary>Daily proration of the price difference for the remaining days of the period (preview only; provider is the source of truth).</summary>
    public static decimal ProrationPhp(decimal currentMonthlyPrice, decimal newMonthlyPrice, int daysRemaining, int daysInPeriod) =>
        daysInPeriod <= 0 ? 0m : Math.Round((newMonthlyPrice - currentMonthlyPrice) * Math.Clamp(daysRemaining, 0, daysInPeriod) / daysInPeriod, 2, MidpointRounding.AwayFromZero);
}
