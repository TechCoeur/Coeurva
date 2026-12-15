using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.Extensions.Options;

namespace Coeurva.Api.Services.Ai;

public record AiUsageRecord(Guid Id, Guid TenantId, Guid? UserId, string Model, string Tools, long InputTokens, long OutputTokens, int LatencyMs, decimal CostUsd, string Outcome);

public interface IAiStateStore
{
    Task<AiPlanInfo> GetPlanAsync(Guid tenantId);
    Task<AiTenantState> GetStateAsync(Guid tenantId);
    Task SetConsentAsync(Guid tenantId, Guid userId, bool granted);
    Task SetAdminDisabledAsync(Guid tenantId, bool disabled, string? reason);
    Task<AiUsageCounters> GetCountersAsync(Guid tenantId, Guid? userId);
    Task InsertUsageAsync(AiUsageRecord record);
    Task InsertFeedbackAsync(Guid tenantId, Guid? userId, Guid usageId, int rating, string? comment);
    Task<IReadOnlyList<AiUsageSummary>> GetUsageSummaryAsync(int days);
}

public record AiUsageSummary(Guid TenantId, string TenantName, int Requests, long InputTokens, long OutputTokens, decimal CostUsd, bool AdminDisabled);

public class AiStateStore(DapperContext dapperContext) : IAiStateStore, IFeatureGate
{
    public async Task<AiPlanInfo> GetPlanAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleOrDefaultAsync<(string? Tier, string? Override, DateTime? Expires)?>(
            """
            SELECT s.plan_tier, t.plan_override_tier, t.plan_override_expires_at
            FROM public.tenants t LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            WHERE t.id = @Id
            """, new { Id = tenantId });
        return row is { } r ? new AiPlanInfo(r.Tier, r.Override, r.Expires) : new AiPlanInfo("free", null, null);
    }

    public async Task<bool> HasFeatureAsync(Guid tenantId, string feature) =>
        feature == "ai_analysis" && PlanRules.IsProOrAbove(await GetPlanAsync(tenantId), DateTime.UtcNow);

    public async Task<AiTenantState> GetStateAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleOrDefaultAsync<(DateTime? Consent, bool Disabled, string? Reason)?>(
            "SELECT consent_at, admin_disabled, admin_disabled_reason FROM public.tenant_ai_settings WHERE tenant_id = @Id", new { Id = tenantId });
        return row is { } r ? new AiTenantState(r.Consent, r.Disabled, r.Reason) : new AiTenantState(null, false, null);
    }

    public async Task SetConsentAsync(Guid tenantId, Guid userId, bool granted)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            INSERT INTO public.tenant_ai_settings (tenant_id, consent_at, consent_by, updated_at)
            VALUES (@TenantId, CASE WHEN @Granted THEN now() END, CASE WHEN @Granted THEN @UserId END, now())
            ON CONFLICT (tenant_id) DO UPDATE
              SET consent_at = CASE WHEN @Granted THEN now() END, consent_by = CASE WHEN @Granted THEN @UserId END, updated_at = now()
            """, new { TenantId = tenantId, UserId = userId, Granted = granted });
    }

    public async Task SetAdminDisabledAsync(Guid tenantId, bool disabled, string? reason)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            INSERT INTO public.tenant_ai_settings (tenant_id, admin_disabled, admin_disabled_reason, updated_at)
            VALUES (@TenantId, @Disabled, @Reason, now())
            ON CONFLICT (tenant_id) DO UPDATE SET admin_disabled = @Disabled, admin_disabled_reason = @Reason, updated_at = now()
            """, new { TenantId = tenantId, Disabled = disabled, Reason = disabled ? reason : null });
    }

    public async Task<AiUsageCounters> GetCountersAsync(Guid tenantId, Guid? userId)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleAsync<(int U, int T, long M)>(
            """
            SELECT
              COUNT(*) FILTER (WHERE user_id = @UserId AND created_at > now() - interval '1 hour' AND outcome <> 'blocked')::int,
              COUNT(*) FILTER (WHERE created_at > now() - interval '1 day' AND outcome <> 'blocked')::int,
              COALESCE(SUM(input_tokens + output_tokens) FILTER (WHERE created_at >= date_trunc('month', now())), 0)::bigint
            FROM public.ai_usage_log WHERE tenant_id = @TenantId
            """, new { TenantId = tenantId, UserId = userId });
        return new AiUsageCounters(row.U, row.T, row.M);
    }

    public async Task InsertUsageAsync(AiUsageRecord r)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            INSERT INTO public.ai_usage_log (id, tenant_id, user_id, model, tools, input_tokens, output_tokens, latency_ms, cost_usd, outcome)
            VALUES (@Id, @TenantId, @UserId, @Model, @Tools, @InputTokens, @OutputTokens, @LatencyMs, @CostUsd, @Outcome)
            """, r);
    }

    public async Task InsertFeedbackAsync(Guid tenantId, Guid? userId, Guid usageId, int rating, string? comment)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            INSERT INTO public.ai_feedback (id, tenant_id, user_id, usage_id, rating, comment)
            SELECT @Id, @TenantId, @UserId, u.id, @Rating, @Comment FROM public.ai_usage_log u WHERE u.id = @UsageId AND u.tenant_id = @TenantId
            """, new { Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, UsageId = usageId, Rating = rating, Comment = comment });
    }

    public async Task<IReadOnlyList<AiUsageSummary>> GetUsageSummaryAsync(int days)
    {
        using var conn = dapperContext.CreateConnection();
        return (await conn.QueryAsync<AiUsageSummary>(
            """
            SELECT t.id AS TenantId, t.name AS TenantName, COUNT(u.id)::int AS Requests,
                   COALESCE(SUM(u.input_tokens), 0)::bigint AS InputTokens, COALESCE(SUM(u.output_tokens), 0)::bigint AS OutputTokens,
                   COALESCE(SUM(u.cost_usd), 0) AS CostUsd, COALESCE(MAX(s.admin_disabled::int), 0) = 1 AS AdminDisabled
            FROM public.tenants t
            JOIN public.ai_usage_log u ON u.tenant_id = t.id AND u.created_at > now() - make_interval(days => @Days)
            LEFT JOIN public.tenant_ai_settings s ON s.tenant_id = t.id
            GROUP BY t.id, t.name ORDER BY CostUsd DESC LIMIT 200
            """, new { Days = days })).ToList();
    }
}
