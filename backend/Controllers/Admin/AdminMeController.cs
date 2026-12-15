using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record AdminMeRow(Guid Id, string FullName, string Email, string PortalRole);
public record AdminMeResponse(Guid Id, string FullName, string Email, string PortalRole, bool MfaVerified);

[ApiController]
[Route("api/admin/me")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminMeController(DapperContext dapperContext) : ControllerBase
{
    // GET /api/admin/me — who am I? Drives role-aware navigation in the portal.
    // The role returned is for display only; every mutating endpoint re-checks it server-side.
    [HttpGet]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var sub = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        using var conn = dapperContext.CreateConnection();
        var me = await conn.QuerySingleOrDefaultAsync<AdminMeRow>(
            new CommandDefinition(
                """
                SELECT id AS Id, full_name AS FullName, email AS Email, portal_role AS PortalRole
                FROM public.admin_users
                WHERE id = @Id
                """,
                new { Id = userId },
                cancellationToken: ct));

        if (me is null)
            return NotFound(new { error = "No portal profile for this account." });

        return Ok(new AdminMeResponse(
            me.Id, me.FullName, me.Email, me.PortalRole,
            AdminRequirementHandler.HasVerifiedMfa(User)));
    }
}
