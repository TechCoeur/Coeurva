using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record TenantSearchResult(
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
public class AdminTenantsController(DapperContext dapperContext) : ControllerBase
{
    [HttpGet("tenants")]
    public async Task<IActionResult> SearchTenants([FromQuery] string? q)
    {
        if (string.IsNullOrWhiteSpace(q))
            return BadRequest(new { error = "Query parameter 'q' is required." });

        var isUuid = Guid.TryParse(q, out var tenantId);

        using var conn = dapperContext.CreateConnection();

        var results = await conn.QueryAsync<TenantSearchResult>(
            """
            SELECT
                t.id                                    AS TenantId,
                t.name                                  AS BusinessName,
                u.email                                 AS OwnerEmail,
                NULL::text                              AS PlanTier,
                t.is_active                             AS IsActive,
                t.created_at                            AS CreatedAt,
                COUNT(DISTINCT tu.user_id)::int         AS UserCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            WHERE
                (@IsUuid AND t.id = @TenantId)
                OR (NOT @IsUuid AND (
                    t.name ILIKE @Pattern
                    OR u.email ILIKE @Pattern
                ))
            GROUP BY t.id, t.name, t.is_active, t.created_at, u.email
            ORDER BY t.created_at DESC
            LIMIT 50
            """,
            new
            {
                IsUuid = isUuid,
                TenantId = isUuid ? tenantId : Guid.Empty,
                Pattern = $"%{q}%",
            });

        return Ok(results);
    }
}
