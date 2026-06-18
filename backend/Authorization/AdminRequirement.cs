using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Authorization;

public class AdminRequirement : IAuthorizationRequirement { }

public class AdminRequirementHandler : AuthorizationHandler<AdminRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AdminRequirement requirement)
    {
        // Check for a flat claim first (won't be present with Supabase JWTs, but
        // keeps the handler future-proof).
        var flat = context.User.FindFirst(CoeurvaClaimTypes.TechcoeurAdmin);
        if (flat?.Value is "true" or "True")
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        // Supabase embeds custom fields inside the app_metadata JSON object claim,
        // e.g. { "app_metadata": { "techcoeur_admin": true } }.
        // ASP.NET's JWT handler stores this as a single claim whose Value is the
        // serialised JSON string — we need to parse it to find the nested flag.
        var appMeta = context.User.FindFirst("app_metadata");
        if (appMeta is not null)
        {
            try
            {
                using var doc = JsonDocument.Parse(appMeta.Value);
                if (doc.RootElement.TryGetProperty("techcoeur_admin", out var prop) &&
                    prop.ValueKind == JsonValueKind.True)
                {
                    context.Succeed(requirement);
                }
            }
            catch (JsonException) { /* malformed claim — deny */ }
        }

        return Task.CompletedTask;
    }
}
