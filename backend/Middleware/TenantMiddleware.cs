using Coeurva.Api.Data;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Middleware;

public class TenantMiddleware(RequestDelegate next)
{
    private const string TenantHeader = "X-Tenant-Slug";

    public async Task InvokeAsync(HttpContext context, AppDbContext db, ITenantContext tenantContext)
    {
        // Skip tenant resolution for public endpoints
        if (context.Request.Path.StartsWithSegments("/health") ||
            context.Request.Path.StartsWithSegments("/auth") ||
            context.Request.Path.StartsWithSegments("/api/auth") ||
            context.Request.Path.StartsWithSegments("/api/onboarding") ||
            context.Request.Path.StartsWithSegments("/api/email") ||
            context.Request.Path.StartsWithSegments("/api/join"))
        {
            await next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue(TenantHeader, out var slug) || string.IsNullOrWhiteSpace(slug))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = $"Missing required header: {TenantHeader}" });
            return;
        }

        var tenant = await db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Slug == slug.ToString().ToLowerInvariant() && t.IsActive);

        if (tenant is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "Tenant not found or inactive." });
            return;
        }

        tenantContext.SetTenant(tenant);
        await next(context);
    }
}
