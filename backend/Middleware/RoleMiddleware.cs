using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Middleware;

public class RoleMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db, ITenantContext tenantContext)
    {
        // Only resolve role for authenticated requests inside a tenant context
        if (context.User.Identity?.IsAuthenticated == true && tenantContext.HasTenant)
        {
            var sub = context.User.FindFirst("sub")?.Value
                   ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (sub is not null && Guid.TryParse(sub, out var userId))
            {
                var userRole = await db.UserRoles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.UserId == userId && r.TenantId == tenantContext.TenantId);

                if (userRole is not null)
                {
                    var identity = (ClaimsIdentity)context.User.Identity;
                    identity.AddClaim(new Claim(CoeurvaClaimTypes.TenantRole, userRole.Role.ToString()));
                    identity.AddClaim(new Claim(CoeurvaClaimTypes.TenantId, userRole.TenantId.ToString()));
                }
            }
        }

        await next(context);
    }
}
