using System.Security.Claims;
using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Middleware;

// Catches admin sessions that were suspended mid-session: the Supabase JWT is
// still valid (sign-out/claim revocation is best-effort and async), so we check
// admin_users.is_active on every /api/admin/* request as the source of truth.
public class AdminActiveGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            context.Request.Path.StartsWithSegments("/api/admin"))
        {
            var sub = context.User.FindFirst("sub")?.Value
                   ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (sub is not null && Guid.TryParse(sub, out var userId))
            {
                var isActive = await db.AdminUsers
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => (bool?)u.IsActive)
                    .FirstOrDefaultAsync();

                if (isActive == false)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = "Portal access suspended" });
                    return;
                }
            }
        }

        await next(context);
    }
}
