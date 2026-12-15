using System.Security.Claims;
using Coeurva.Api.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Admin Authentication and Authorization
///
///   Scenario 1 — JWT with techcoeur_admin = true grants AdminOnly policy
///     Given a valid Supabase JWT containing techcoeur_admin = true in claims
///     When the JWT is validated and the AdminOnly policy is evaluated
///     Then the policy succeeds and the request is allowed
///
///   Scenario 2 — JWT without techcoeur_admin claim is denied
///     Given a valid Supabase JWT with no techcoeur_admin claim
///     When the AdminOnly policy is evaluated
///     Then the policy fails and the request is rejected
///
///   Scenario 3 — Tenant JWT (no admin claim) is rejected on admin endpoints
///     Given a JWT issued for a regular Coeurva tenant user
///     When it is used to call /api/admin/*
///     Then the AdminOnly policy fails and a 403 is returned
///
///   Scenario 4 — Admin JWT carries no tenant role and is rejected on tenant endpoints
///     Given a JWT with techcoeur_admin = true but no coeurva:tenant_role claim
///     When the ViewerOrAbove policy is evaluated
///     Then the policy fails
/// </summary>
public class AdminAuthTests
{
    private const string TestJwtSecret = "G8l9eIoFRh+RxVyyZyuUI6ZKdhZyIkoofHMdat37MBZ8jj8r9Q5k23hwhQyQvjdy0stCwHQjh6TVlPh3YbeDSw==";
    private const string TestSupabaseUrl = "https://fnyxhsictgsmdleceadg.supabase.co";

    // ── Scenario 1 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AdminClaim_GrantsAdminOnlyPolicy()
    {
        var principal = BuildPrincipal([
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("aal", "aal2"),
            new Claim("email", "boon.quitoriano@gmail.com"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.True(result.Succeeded, "AdminOnly policy should succeed when techcoeur_admin = true and MFA is verified");
    }

    // ── MFA enforcement ──────────────────────────────────────────────────────

    [Fact]
    public async Task AdminWithPasswordOnlySession_Aal1_IsDenied()
    {
        var principal = BuildPrincipal([
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("aal", "aal1"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded, "An admin session that has not completed MFA (aal1) must be denied");
    }

    [Fact]
    public async Task AdminWithoutAalClaim_IsDenied()
    {
        var principal = BuildPrincipal([new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true")]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded, "A token with no aal claim must not be treated as MFA-verified");
    }

    [Fact]
    public async Task Aal2WithoutAdminFlag_IsDenied()
    {
        var principal = BuildPrincipal([new Claim("aal", "aal2")]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded, "MFA alone must not grant admin access");
    }

    [Fact]
    public async Task AdminWithAal1_IsAllowed_WhenMfaEnforcementDisabled()
    {
        var principal = BuildPrincipal([
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("aal", "aal1"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly, requireMfa: false);

        Assert.True(result.Succeeded, "ADMIN_REQUIRE_MFA=false is the documented local-development escape hatch");
    }

    // ── Scenario 2 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task MissingAdminClaim_DeniesAdminOnlyPolicy()
    {
        var principal = BuildPrincipal([
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(CoeurvaClaimTypes.TenantRole, "owner"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded, "AdminOnly policy should fail when techcoeur_admin claim is absent");
    }

    // ── Scenario 3 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task TenantJwt_DeniesAdminOnlyPolicy()
    {
        // Regular tenant JWT: has tenant role claims, no admin claim
        var principal = BuildPrincipal([
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(CoeurvaClaimTypes.TenantId, Guid.NewGuid().ToString()),
            new Claim(CoeurvaClaimTypes.TenantRole, "owner"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded, "Tenant JWT must not pass AdminOnly policy");
    }

    // ── Scenario 4 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AdminJwt_DeniesViewerOrAbovePolicy()
    {
        // Admin JWT has no tenant role
        var principal = BuildPrincipal([
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
        ]);

        var result = await EvaluatePolicy(principal, Policies.ViewerOrAbove);

        Assert.False(result.Succeeded, "Admin JWT with no tenant role must not pass tenant role policies");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ClaimsPrincipal BuildPrincipal(IEnumerable<Claim> claims)
    {
        var identity = new ClaimsIdentity(claims, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<AuthorizationResult> EvaluatePolicy(
        ClaimsPrincipal principal,
        string policyName,
        bool requireMfa = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ADMIN_REQUIRE_MFA"] = requireMfa.ToString() })
                .Build());
        services.AddAuthorizationCore(options =>
        {
            options.AddPolicy(Policies.AdminOnly,      p => p.AddRequirements(new AdminRequirement()));
            options.AddPolicy(Policies.ViewerOrAbove,  p => p.AddRequirements(new RoleRequirement(Coeurva.Api.Entities.Role.Viewer)));
        });
        services.AddSingleton<IAuthorizationHandler, AdminRequirementHandler>();
        services.AddSingleton<IAuthorizationHandler, RoleRequirementHandler>();

        var provider = services.BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthorizationService>();

        return await authService.AuthorizeAsync(principal, resource: null, policyName);
    }
}
