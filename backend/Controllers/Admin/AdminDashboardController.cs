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

        var stats = await conn.QuerySingleAsync<DashboardStats>(
            """
            SELECT
                COUNT(*)::int                                                       AS TotalTenants,
                COUNT(*) FILTER (
                    WHERE t.created_at >= NOW() - INTERVAL '7 days'
                )::int                                                              AS NewThisWeek,
                COUNT(DISTINCT tu.tenant_id) FILTER (
                    WHERE au.last_sign_in_at >= NOW() - INTERVAL '30 days'
                )::int                                                              AS ActiveLast30Days,
                COUNT(*)::int                                                       AS TotalTenantsForPct,
                0                                                                   AS FailedJobsLast24H
            FROM public.tenants t
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN auth.users au ON au.id = tu.user_id
            """);

        var plans = await conn.QuerySingleAsync<PlanBreakdown>(
            """
            SELECT
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'starter')::int    AS Starter,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'pro')::int        AS Pro,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'business')::int   AS Business,
                COUNT(*) FILTER (WHERE LOWER(s.plan_tier) = 'enterprise')::int AS Enterprise,
                COUNT(*) FILTER (
                    WHERE s.plan_tier IS NULL
                       OR LOWER(s.plan_tier) NOT IN ('starter','pro','business','enterprise')
                )::int                                                          AS Other
            FROM public.tenants t
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            """);

        // Daily new registrations for the last 7 days (including today)
        var dailyRows = await conn.QueryAsync<(DateTime Day, int Count)>(
            """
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
            ORDER BY gs.day
            """);

        var daily = dailyRows.Select(r => new DailyRegistration(
            r.Day.ToString("ddd"),
            r.Count
        )).ToList();

        var last7 = daily.Sum(d => d.Count);
        var last30 = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM public.tenants WHERE created_at >= NOW() - INTERVAL '30 days'");

        return Ok(new
        {
            stats,
            plans,
            registrations = new { last7, last30, daily },
            // Error log not yet implemented — placeholder zeros
            errors = new { count = 0, tenantsAffected = 0, recent = Array.Empty<object>() },
        });
    }
}
