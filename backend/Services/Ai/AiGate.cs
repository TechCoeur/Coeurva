namespace Coeurva.Api.Services.Ai;

public record AiPlanInfo(string? PlanTier, string? OverrideTier, DateTime? OverrideExpiresAt);
public record AiTenantState(DateTime? ConsentAt, bool AdminDisabled, string? AdminDisabledReason);
public record AiUsageCounters(int UserLastHour, int TenantLastDay, long TenantMonthTokens);

public enum AiAvailability { Available, NotConfigured, AdminDisabled, UpgradeRequired, ConsentRequired, RateLimited, BudgetExceeded }

/// <summary>Reusable feature gate (also used by plan billing, CRVA-100): effective tier = unexpired admin override, else subscription tier.</summary>
public interface IFeatureGate
{
    Task<bool> HasFeatureAsync(Guid tenantId, string feature);
}

public static class PlanRules
{
    private static readonly string[] ProAndAbove = ["pro", "business", "enterprise"];

    public static string EffectiveTier(AiPlanInfo plan, DateTime nowUtc) =>
        (plan.OverrideTier is { Length: > 0 } o && (plan.OverrideExpiresAt is null || plan.OverrideExpiresAt > nowUtc)
            ? o : plan.PlanTier ?? "free").Trim().ToLowerInvariant();

    public static bool IsProOrAbove(AiPlanInfo plan, DateTime nowUtc) => ProAndAbove.Contains(EffectiveTier(plan, nowUtc));
}

/// <summary>Pure decision (kill switch → plan → consent → limits) so every gate is unit-testable without a provider.</summary>
public static class AiGate
{
    public static AiAvailability Evaluate(
        bool configured, AiTenantState state, AiPlanInfo plan, AiUsageCounters usage, AiOptions options, DateTime nowUtc)
    {
        if (!configured) return AiAvailability.NotConfigured;
        if (state.AdminDisabled) return AiAvailability.AdminDisabled;
        if (!PlanRules.IsProOrAbove(plan, nowUtc)) return AiAvailability.UpgradeRequired;
        if (state.ConsentAt is null) return AiAvailability.ConsentRequired;
        if (usage.UserLastHour >= options.PerUserPerHour || usage.TenantLastDay >= options.PerTenantPerDay) return AiAvailability.RateLimited;
        if (usage.TenantMonthTokens >= options.MonthlyTokenBudgetPerTenant) return AiAvailability.BudgetExceeded;
        return AiAvailability.Available;
    }

    public static string Message(AiAvailability a) => a switch
    {
        AiAvailability.NotConfigured => "AI Analysis is not available right now.",
        AiAvailability.AdminDisabled => "AI Analysis has been disabled for your business. Contact support if you think this is a mistake.",
        AiAvailability.UpgradeRequired => "AI Analysis is part of the Pro plan. Upgrade to ask questions about your finances.",
        AiAvailability.ConsentRequired => "An Owner needs to approve sharing summarised figures with the AI provider before AI Analysis can be used.",
        AiAvailability.RateLimited => "You've reached the question limit for now. Please try again a little later.",
        AiAvailability.BudgetExceeded => "Your business has used this month's AI allowance. It resets next month.",
        _ => "",
    };

    public static string Code(AiAvailability a) => a switch
    {
        AiAvailability.NotConfigured => "not_configured",
        AiAvailability.AdminDisabled => "disabled",
        AiAvailability.UpgradeRequired => "upgrade_required",
        AiAvailability.ConsentRequired => "consent_required",
        AiAvailability.RateLimited => "rate_limited",
        AiAvailability.BudgetExceeded => "budget_exceeded",
        _ => "available",
    };
}
