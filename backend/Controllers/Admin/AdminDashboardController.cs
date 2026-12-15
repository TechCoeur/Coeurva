using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record DashboardStats(
    int TotalTenants,
    int NewThisWeek,
    int ActiveLast30Days,
    int TotalTenantsForPct,
    int FailedJobsLast24H,
    int PendingOnboarding,
    int CancelledOnboarding);

public record RecentErrorRow(
    DateTime Time,
    string TenantName,
    string TenantCode,
    string Source,
    string Message,
    int? HttpStatus,
    bool IsJob);

public record PlanBreakdown(
    int Starter,
    int Pro,
    int Business,
    int Enterprise,
    int Other);

public record DailyRegistration(string Day, int Count);

public record PendingTenantRow(
    Guid TenantId,
    string BusinessName,
    string OwnerEmail,
    string? Phone,
    string PlanTier,
    string? OnboardedByEmail,
    bool HasOpenTicket,
    DateTime CreatedAt);

public record CancelledTenantRow(
    Guid Id,
    string BusinessName,
    string OwnerEmail,
    string? Phone,
    string PlanTier,
    string? OnboardedByEmail,
    DateTime CancelledAt);

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminDashboardController(DapperContext dapperContext) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard()
    {
        using var conn = dapperContext.CreateConnection();

        // All queries sent in a single round-trip via QueryMultiple
        using var multi = await conn.QueryMultipleAsync(
            """
            -- 1. Stats
            SELECT
                COUNT(DISTINCT t.id)::int                                           AS TotalTenants,
                COUNT(DISTINCT t.id) FILTER (
                    WHERE t.created_at >= NOW() - INTERVAL '7 days'
                )::int                                                              AS NewThisWeek,
                COUNT(DISTINCT tu.tenant_id) FILTER (
                    WHERE au.last_sign_in_at >= NOW() - INTERVAL '30 days'
                    AND t.onboarding_completed = true
                )::int                                                              AS ActiveLast30Days,
                COUNT(DISTINCT t.id) FILTER (WHERE t.onboarding_completed = true)::int AS TotalTenantsForPct,
                (SELECT COUNT(*)::int FROM public.app_errors
                 WHERE http_status IS NULL
                   AND occurred_at >= NOW() - INTERVAL '24 hours')                 AS FailedJobsLast24H,
                COUNT(DISTINCT t.id) FILTER (WHERE t.onboarding_completed = false)::int AS PendingOnboarding,
                (SELECT COUNT(*)::int FROM public.onboarding_cancellations)        AS CancelledOnboarding,
                (SELECT COUNT(*)::int FROM public.tenants
                 WHERE created_at >= NOW() - INTERVAL '30 days')                   AS Last30
            FROM public.tenants t
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN auth.users au ON au.id = tu.user_id;

            -- 2. Plan breakdown — only fully onboarded tenants
            SELECT
                COUNT(*) FILTER (
                    WHERE LOWER(s.plan_tier) IN ('starter','free')
                )::int                                                              AS Starter,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'pro')::int            AS Pro,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'business')::int       AS Business,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'enterprise')::int     AS Enterprise,
                COUNT(*) FILTER (
                    WHERE s.plan_tier IS NULL
                       OR LOWER(s.plan_tier) NOT IN ('starter','free','pro','business','enterprise')
                )::int                                                              AS Other
            FROM public.tenants t
            JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            WHERE t.onboarding_completed = true;

            -- 3. Daily new registrations — last 7 days
            SELECT
                gs.day::date        AS Day,
                COUNT(t.id)::int    AS Count
            FROM generate_series(
                (NOW() AT TIME ZONE 'Asia/Manila')::date - INTERVAL '6 days',
                (NOW() AT TIME ZONE 'Asia/Manila')::date,
                INTERVAL '1 day'
            ) AS gs(day)
            LEFT JOIN public.tenants t
                ON (t.created_at AT TIME ZONE 'Asia/Manila')::date = gs.day::date
            GROUP BY gs.day
            ORDER BY gs.day;

            -- 4. Errors in the last 24h (platform-wide)
            SELECT
                COUNT(*)::int                          AS Count,
                COUNT(DISTINCT ae.tenant_id)::int       AS TenantsAffected
            FROM public.app_errors ae
            WHERE ae.occurred_at >= NOW() - INTERVAL '24 hours';

            -- 5. Most recent errors in the last 24h, for the table
            SELECT
                ae.occurred_at                          AS Time,
                COALESCE(t.name, 'Platform')             AS TenantName,
                COALESCE(t.id::text, '')                 AS TenantCode,
                ae.source                                AS Source,
                ae.message                               AS Message,
                ae.http_status                           AS HttpStatus,
                (ae.http_status IS NULL)                 AS IsJob
            FROM public.app_errors ae
            LEFT JOIN public.tenants t ON t.id = ae.tenant_id
            WHERE ae.occurred_at >= NOW() - INTERVAL '24 hours'
            ORDER BY ae.occurred_at DESC
            LIMIT 20;
            """);

        var statsRaw     = await multi.ReadSingleAsync<dynamic>();
        var plans        = await multi.ReadSingleAsync<PlanBreakdown>();
        var dailyRows    = await multi.ReadAsync<(DateTime Day, int Count)>();
        var errorSummary = await multi.ReadSingleAsync<(int Count, int TenantsAffected)>();
        var recentErrors = await multi.ReadAsync<RecentErrorRow>();

        var stats = new DashboardStats(
            (int)statsRaw.totaltenants,
            (int)statsRaw.newthisweek,
            (int)statsRaw.activelast30days,
            (int)statsRaw.totaltenantsforpct,
            (int)statsRaw.failedjobslast24h,
            (int)statsRaw.pendingonboarding,
            (int)statsRaw.cancelledonboarding);

        var daily = dailyRows.Select(r => new DailyRegistration(
            r.Day.ToString("ddd"),
            r.Count
        )).ToList();

        var last7  = daily.Sum(d => d.Count);
        var last30 = (int)statsRaw.last30;

        var overallHealth =
            errorSummary.Count > 20 ? "outage" :
            errorSummary.Count >= 5 || stats.FailedJobsLast24H > 0 ? "degraded" :
            "operational";

        return Ok(new
        {
            stats,
            plans,
            registrations = new { last7, last30, daily },
            errors = new
            {
                count = errorSummary.Count,
                tenantsAffected = errorSummary.TenantsAffected,
                recent = recentErrors.Select(e => new
                {
                    time = e.Time,
                    tenantName = e.TenantName,
                    tenantCode = e.TenantCode,
                    source = e.Source,
                    message = e.Message,
                    httpStatus = e.HttpStatus?.ToString(),
                    isJob = e.IsJob,
                }),
            },
            overallHealth,
            lastRefreshed = DateTime.UtcNow,
        });
    }

    // Lightweight endpoint for sidebar badge counts
    [HttpGet("badges")]
    public async Task<IActionResult> GetBadges()
    {
        using var conn = dapperContext.CreateConnection();

        using var multi = await conn.QueryMultipleAsync(
            """
            SELECT COUNT(*)::int FROM public.onboarding_tickets WHERE status = 'open';
            SELECT 0::int;
            """);

        var tickets = await multi.ReadSingleAsync<int>();
        var errors  = await multi.ReadSingleAsync<int>();

        return Ok(new { tickets, errors });
    }

    // List tenants who haven't completed onboarding yet
    [HttpGet("onboarding-pending")]
    public async Task<IActionResult> GetPendingOnboarding()
    {
        using var conn = dapperContext.CreateConnection();

        var rows = await conn.QueryAsync<PendingTenantRow>(
            """
            SELECT
                t.id                        AS TenantId,
                t.name                      AS BusinessName,
                COALESCE(u.email, '')       AS OwnerEmail,
                t.phone                     AS Phone,
                COALESCE(s.plan_tier, 'starter') AS PlanTier,
                t.onboarded_by_email        AS OnboardedByEmail,
                EXISTS (
                    SELECT 1 FROM public.onboarding_tickets ot
                    WHERE ot.tenant_id = t.id AND ot.status = 'open'
                )                           AS HasOpenTicket,
                t.created_at                AS CreatedAt
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            WHERE t.onboarding_completed = false
            ORDER BY t.created_at DESC
            """);

        return Ok(rows);
    }

    // List tenants who cancelled onboarding
    [HttpGet("onboarding-cancelled")]
    public async Task<IActionResult> GetCancelledOnboarding()
    {
        using var conn = dapperContext.CreateConnection();

        var rows = await conn.QueryAsync<CancelledTenantRow>(
            """
            SELECT
                id                  AS Id,
                business_name       AS BusinessName,
                owner_email         AS OwnerEmail,
                phone               AS Phone,
                plan_tier           AS PlanTier,
                onboarded_by_email  AS OnboardedByEmail,
                cancelled_at        AS CancelledAt
            FROM public.onboarding_cancellations
            ORDER BY cancelled_at DESC
            """);

        return Ok(rows);
    }
}
