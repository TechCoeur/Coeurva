using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Authorization;

public class AdminRequirement : IAuthorizationRequirement { }

/// <summary>
/// Grants the AdminOnly policy when BOTH hold:
///   1. the token carries the techcoeur_admin flag, and
///   2. the session passed MFA (Supabase "aal" claim == "aal2"), unless MFA enforcement is
///      switched off with ADMIN_REQUIRE_MFA=false (local development only).
/// A password-only (aal1) session therefore cannot call any /api/admin endpoint, even though
/// the JWT is otherwise valid.
/// </summary>
public class AdminRequirementHandler(IConfiguration? configuration = null)
    : AuthorizationHandler<AdminRequirement>
{
    public const string MfaAssuranceClaim = "aal";
    public const string MfaAssuranceSatisfied = "aal2";

    private readonly bool _requireMfa =
        configuration?.GetValue<bool?>("ADMIN_REQUIRE_MFA") ?? true;

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AdminRequirement requirement)
    {
        if (HasAdminFlag(context.User) && (!_requireMfa || HasVerifiedMfa(context.User)))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }

    /// <summary>True when the token carries the techcoeur_admin flag (regardless of MFA).</summary>
    public static bool HasAdminFlag(ClaimsPrincipal user)
    {
        // Flat claim — not emitted by Supabase today, but keeps the handler future-proof.
        if (user.FindFirst(CoeurvaClaimTypes.TechcoeurAdmin)?.Value is "true" or "True")
            return true;

        // Supabase nests custom fields inside the app_metadata JSON claim:
        //   { "app_metadata": { "techcoeur_admin": true } }
        // ASP.NET stores it as one claim whose value is the serialised JSON.
        var appMeta = user.FindFirst("app_metadata");
        if (appMeta is null) return false;

        try
        {
            using var doc = JsonDocument.Parse(appMeta.Value);
            return doc.RootElement.TryGetProperty("techcoeur_admin", out var prop) &&
                   prop.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false; // malformed claim — deny
        }
    }

    /// <summary>True when the session was elevated with a second factor (aal2).</summary>
    public static bool HasVerifiedMfa(ClaimsPrincipal user) =>
        string.Equals(user.FindFirst(MfaAssuranceClaim)?.Value, MfaAssuranceSatisfied,
            StringComparison.Ordinal);
}
