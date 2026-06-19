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
    int FailedJobsLast24H);

public record PlanBreakdown(
    int Starter,
    int Pro,
    int Business,
    int Enterprise,
    int Other);

public record DailyRegistration(string Day, int Count);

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
            -- 1. Stats (includes last30 as subquery to avoid a 4th trip)
            SELECT
                COUNT(*)::int                                                       AS TotalTenants,
                COUNT(*) FILTER (
                    WHERE t.created_at >= NOW() - INTERVAL '7 days'
                )::int                                                              AS NewThisWeek,
                COUNT(DISTINCT tu.tenant_id) FILTER (
                    WHERE au.last_sign_in_at >= NOW() - INTERVAL '30 days'
                )::int                                                              AS ActiveLast30Days,
                COUNT(*)::int                                                       AS TotalTenantsForPct,
                0                                                                   AS FailedJobsLast24H,
                (SELECT COUNT(*)::int FROM public.tenants
                 WHERE created_at >= NOW() - INTERVAL '30 days')                   AS Last30
            FROM public.tenants t
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN auth.users au ON au.id = tu.user_id;

            -- 2. Plan breakdown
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
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id;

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
            """);

        var statsRaw = await multi.ReadSingleAsync<dynamic>();
        var plans    = await multi.ReadSingleAsync<PlanBreakdown>();
        var dailyRows = await multi.ReadAsync<(DateTime Day, int Count)>();

        var stats = new DashboardStats(
            (int)statsRaw.totaltenants,
            (int)statsRaw.newthisweek,
            (int)statsRaw.activelast30days,
            (int)statsRaw.totaltenantsforpct,
            (int)statsRaw.failedjobslast24h);

        var daily = dailyRows.Select(r => new DailyRegistration(
            r.Day.ToString("ddd"),
            r.Count
        )).ToList();

        var last7  = daily.Sum(d => d.Count);
        var last30 = (int)statsRaw.last30;

        return Ok(new
        {
            stats,
            plans,
            registrations = new { last7, last30, daily },
            errors = new { count = 0, tenantsAffected = 0, recent = Array.Empty<object>() },
        });
    }

    // Lightweight endpoint for sidebar badge counts — avoids duplicating
    // the heavy dashboard query just to show error/ticket counts in the nav.
    [HttpGet("badges")]
    public async Task<IActionResult> GetBadges()
    {
        using var conn = dapperContext.CreateConnection();

        using var multi = await conn.QueryMultipleAsync(
            """
            SELECT COUNT(*)::int AS Count FROM public.onboarding_tickets WHERE status = 'open';
            SELECT 0::int AS Count;
            """);

        var tickets = await multi.ReadSingleAsync<int>();
        var errors  = await multi.ReadSingleAsync<int>();

        return Ok(new { tickets, errors });
    }
}
