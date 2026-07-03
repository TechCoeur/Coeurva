using System.Security.Claims;
using Coeurva.Api.Data;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Middleware;

public class TenantMiddleware(RequestDelegate next)
{
    private const string TenantHeader = "X-Tenant-Slug";

    public async Task InvokeAsync(HttpContext context, AppDbContext db, ITenantContext tenantContext)
    {
        // Skip tenant resolution for public endpoints and admin routes
        if (context.Request.Path.StartsWithSegments("/health") ||
            context.Request.Path.StartsWithSegments("/auth") ||
            context.Request.Path.StartsWithSegments("/api/auth") ||
            context.Request.Path.StartsWithSegments("/api/onboarding") ||
            context.Request.Path.StartsWithSegments("/api/onboard") ||
            context.Request.Path.StartsWithSegments("/api/email") ||
            context.Request.Path.StartsWithSegments("/api/join") ||
            context.Request.Path.StartsWithSegments("/api/admin") ||
            context.Request.Path.StartsWithSegments("/api/webhooks") ||
            context.Request.Path.StartsWithSegments("/admin") ||
            context.Request.Path.StartsWithSegments("/hangfire") ||
            (context.Request.Method == HttpMethods.Patch &&
             context.Request.Path.Value?.EndsWith("/viewed", StringComparison.OrdinalIgnoreCase) == true))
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
            .FirstOrDefaultAsync(t => t.Slug == slug.ToString().ToLowerInvariant());

        if (tenant is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "Tenant not found or inactive." });
            return;
        }

        if (!tenant.IsActive)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "Account suspended", reason = tenant.SuspensionReason });
            return;
        }

        // For authenticated requests, strictly verify the JWT user is an active member of this tenant.
        // This prevents a valid JWT from one tenant being used to access another tenant's data
        // by forging the X-Tenant-Slug header.
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var sub = context.User.FindFirst("sub")?.Value
                   ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (sub is null || !Guid.TryParse(sub, out var userId))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "Invalid authentication token." });
                return;
            }

            var isMember = await db.TenantUsers
                .AsNoTracking()
                .AnyAsync(tu => tu.UserId == userId && tu.TenantId == tenant.Id && tu.IsActive);

            if (!isMember)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Access denied: you are not a member of this tenant." });
                return;
            }
        }

        tenantContext.SetTenant(tenant);

        if (context.Request.Headers.TryGetValue("X-Sub-Account-ID", out var subAccountHeader)
            && Guid.TryParse(subAccountHeader, out var subAccountId))
        {
            // Validate the sub-account belongs to this tenant before accepting it.
            // Prevents cross-tenant scope injection via a forged header.
            var subAccountBelongsToTenant = await db.SubAccounts
                .AsNoTracking()
                .AnyAsync(s => s.Id == subAccountId && s.TenantId == tenant.Id && !s.IsDeleted);

            if (!subAccountBelongsToTenant)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Sub-account not found or does not belong to this tenant." });
                return;
            }

            tenantContext.SetSubAccountId(subAccountId);
        }

        await next(context);
    }
}
