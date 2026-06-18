using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record DashboardStats(
    int TotalTenants,
    int ActiveTenants,
    int SuspendedTenants,
    int NewTenantsThisMonth,
    int TotalUsers);

public record RecentTenantRow(
    Guid TenantId,
    string BusinessName,
    string? OwnerEmail,
    string? PlanTier,
    bool IsActive,
    DateTime CreatedAt,
    int UserCount);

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
                COUNT(*)::int                                                   AS TotalTenants,
                COUNT(*) FILTER (WHERE t.is_active = true)::int                AS ActiveTenants,
                COUNT(*) FILTER (WHERE t.is_active = false)::int               AS SuspendedTenants,
                COUNT(*) FILTER (
                    WHERE t.created_at >= date_trunc('month', NOW())
                )::int                                                          AS NewTenantsThisMonth,
                (SELECT COUNT(*)::int FROM public.tenant_users
                 WHERE is_active = true)                                        AS TotalUsers
            FROM public.tenants t
            """);

        var recentTenants = await conn.QueryAsync<RecentTenantRow>(
            """
            SELECT
                t.id                                    AS TenantId,
                t.name                                  AS BusinessName,
                u.email                                 AS OwnerEmail,
                s.plan_tier                             AS PlanTier,
                t.is_active                             AS IsActive,
                t.created_at                            AS CreatedAt,
                COUNT(DISTINCT tu.user_id)::int         AS UserCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            GROUP BY t.id, t.name, t.is_active, t.created_at, u.email, s.plan_tier
            ORDER BY t.created_at DESC
            LIMIT 8
            """);

        return Ok(new { stats, recentTenants });
    }
}
