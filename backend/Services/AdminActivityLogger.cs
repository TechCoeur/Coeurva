using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Coeurva.Api.Services;

public sealed record AdminActivityEntry(string Action, string? TargetType, string? TargetId, Guid? TenantId, Guid? ActorId, string? ActorEmail,
    string? ActorRole, string? IpAddress, int? HttpStatus, string? Detail);

public interface IAdminActivityLogger
{
    /// <summary>Never throws: a logging failure must not fail the admin request (NFR).</summary>
    Task LogAsync(AdminActivityEntry entry);
}

public sealed class AdminActivityLogger(DapperContext dapperContext, ILogger<AdminActivityLogger> logger) : IAdminActivityLogger
{
    public async Task LogAsync(AdminActivityEntry e)
    {
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                """
                INSERT INTO public.admin_activity_logs (id, actor_id, actor_email, actor_role, action, target_type, target_id, tenant_id, ip_address, http_status, detail)
                VALUES (@Id, @ActorId, @ActorEmail, @ActorRole, @Action, @TargetType, @TargetId, @TenantId, @Ip, @HttpStatus, @Detail)
                """,
                new
                {
                    Id = Guid.NewGuid(), e.ActorId, ActorEmail = e.ActorEmail, e.ActorRole, e.Action, e.TargetType,
                    TargetId = LogRedactor.Redact(e.TargetId, 100), e.TenantId, Ip = e.IpAddress, e.HttpStatus, Detail = LogRedactor.Redact(e.Detail, 500),
                });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write admin activity entry {Action}", e.Action);
        }
    }
}

/// <summary>Marks an admin controller whose mutating (non-GET) actions are recorded in the Activity Log with actor, target and IP.</summary>
public sealed class AdminActivityAttribute() : ServiceFilterAttribute(typeof(AdminActivityFilter));

public sealed partial class AdminActivityFilter(IAdminActivityLogger activity, DapperContext dapperContext) : IAsyncActionFilter
{
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")] private static partial Regex Humps();

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method)) return;

        var status = executed.Result switch { IStatusCodeActionResult r => r.StatusCode, _ => executed.Exception is null ? 200 : 500 };
        if (executed.Exception is not null) status = 500;

        var user = http.User;
        Guid? actorId = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub"), out var id) ? id : null;
        string? role = null;
        if (actorId is not null)
        {
            try
            {
                using var conn = dapperContext.CreateConnection();
                role = await conn.ExecuteScalarAsync<string?>("SELECT portal_role FROM public.admin_users WHERE id = @Id", new { Id = actorId });
            }
            catch { /* role is best-effort */ }
        }

        context.RouteData.Values.TryGetValue("tenantId", out var tenantRaw);
        context.RouteData.Values.TryGetValue("id", out var idRaw);
        Guid? tenantId = Guid.TryParse(tenantRaw?.ToString(), out var t) ? t : null;
        var action = Humps().Replace(context.ActionDescriptor.RouteValues["action"] ?? "unknown", "_").ToLowerInvariant();
        var controller = (context.ActionDescriptor.RouteValues["controller"] ?? "").ToLowerInvariant();

        await activity.LogAsync(new AdminActivityEntry(
            Action: $"{controller}.{action}", TargetType: tenantId is not null ? "Tenant" : controller, TargetId: (tenantRaw ?? idRaw)?.ToString(),
            TenantId: tenantId, ActorId: actorId, ActorEmail: user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email"),
            ActorRole: role, IpAddress: http.Connection.RemoteIpAddress?.ToString(), HttpStatus: status, Detail: null));
    }
}
