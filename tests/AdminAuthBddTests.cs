using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: TechCoeur Support Portal Authentication
///
///   Scenario 1 — Support agent signs in and accesses /admin
///     Given a user with techcoeur_admin = true in their JWT
///     When the AdminOnly policy is evaluated for GET /api/admin/ping
///     Then the policy succeeds and a 200 OK is returned
///
///   Scenario 2 — Tenant user cannot access /admin routes
///     Given a signed-in Coeurva user with a tenant role (e.g. 'owner')
///     When their JWT is used against GET /api/admin/ping
///     Then the AdminOnly policy fails (no techcoeur_admin claim)
///     And the response is 403 Forbidden
///
///   Scenario 3 — Unauthenticated request is rejected
///     Given a request with no JWT
///     When it targets GET /api/admin/ping
///     Then the request is rejected (policy cannot succeed without a claim)
///
///   Scenario 4 — Admin token cannot authenticate tenant endpoints
///     Given an admin JWT with techcoeur_admin = true but no coeurva:tenant_role
///     When the ViewerOrAbove policy is evaluated
///     Then the policy fails — the admin cannot impersonate a tenant user
/// </summary>
public class AdminAuthBddTests
{
    // ── Shared DI bootstrap ───────────────────────────────────────────────────

    private static async Task<AuthorizationResult> EvaluatePolicy(
        ClaimsPrincipal principal,
        string policyName)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddConsole());
        services.AddAuthorizationCore(options =>
        {
            options.AddPolicy(Policies.AdminOnly,
                p => p.AddRequirements(new AdminRequirement()));
            options.AddPolicy(Policies.OwnerOnly,
                p => p.AddRequirements(new RoleRequirement(Coeurva.Api.Entities.Role.Owner)));
            options.AddPolicy(Policies.AccountantOrAbove,
                p => p.AddRequirements(new RoleRequirement(Coeurva.Api.Entities.Role.Accountant)));
            options.AddPolicy(Policies.StaffOrAbove,
                p => p.AddRequirements(new RoleRequirement(Coeurva.Api.Entities.Role.Staff)));
            options.AddPolicy(Policies.ViewerOrAbove,
                p => p.AddRequirements(new RoleRequirement(Coeurva.Api.Entities.Role.Viewer)));
        });
        services.AddSingleton<IAuthorizationHandler, AdminRequirementHandler>();
        services.AddSingleton<IAuthorizationHandler, RoleRequirementHandler>();

        var provider    = services.BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthorizationService>();
        return await authService.AuthorizeAsync(principal, resource: null, policyName);
    }

    private static ClaimsPrincipal BuildPrincipal(params Claim[] claims)
        => new(new ClaimsIdentity(claims, "Test"));

    private static AdminController BuildAdminController(ClaimsPrincipal principal)
    {
        var controller = new AdminController();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
        return controller;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Support agent with admin claim accesses /api/admin/ping
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a user with techcoeur_admin = true in their JWT,
    /// When the AdminOnly policy is evaluated,
    /// Then the policy succeeds.
    /// </summary>
    [Fact]
    public async Task Scenario1_AdminClaim_AdminOnlyPolicySucceeds()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("aal", "aal2"),
            new Claim("email", "boon.quitoriano@gmail.com")
        );

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.True(result.Succeeded,
            "AdminOnly policy must succeed when techcoeur_admin = true and MFA (aal2) is present");
    }

    /// <summary>
    /// And are redirected to /admin/dashboard — the controller action itself
    /// returns 200 OK once the policy gate is passed.
    /// </summary>
    [Fact]
    public void Scenario1_AdminController_PingReturns200()
    {
        var principal  = BuildPrincipal(new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"));
        var controller = BuildAdminController(principal);

        var result = controller.Ping();

        Assert.IsType<OkObjectResult>(result);
    }

    /// <summary>
    /// And the sidebar shows TechCoeur branding — the controller response carries
    /// the portal identifier so the frontend can assert it in integration tests.
    /// </summary>
    [Fact]
    public void Scenario1_AdminController_PingResponseIdentifiesPortal()
    {
        var principal  = BuildPrincipal(new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"));
        var controller = BuildAdminController(principal);

        var result = (OkObjectResult)controller.Ping();
        var json   = System.Text.Json.JsonSerializer.Serialize(result.Value);

        Assert.Contains("TechCoeur Support Portal", json);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Tenant user cannot access /admin routes
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a signed-in Coeurva user with a tenant role,
    /// When the AdminOnly policy is evaluated,
    /// Then the policy fails.
    /// </summary>
    [Fact]
    public async Task Scenario2_TenantJwt_AdminOnlyPolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(CoeurvaClaimTypes.TenantId, Guid.NewGuid().ToString()),
            new Claim(CoeurvaClaimTypes.TenantRole, "owner")
        );

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded,
            "Tenant JWT must not pass AdminOnly — it carries no techcoeur_admin claim");
    }

    [Fact]
    public async Task Scenario2_TenantJwtWithAccountantRole_AdminOnlyPolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TenantRole, "accountant")
        );

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Scenario2_TenantJwtWithStaffRole_AdminOnlyPolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TenantRole, "staff")
        );

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Scenario2_TenantJwtWithViewerRole_AdminOnlyPolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TenantRole, "viewer")
        );

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Unauthenticated request is rejected
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a request with no JWT (anonymous principal),
    /// When the AdminOnly policy is evaluated,
    /// Then the policy fails — no claim can be found.
    /// </summary>
    [Fact]
    public async Task Scenario3_AnonymousPrincipal_AdminOnlyPolicyFails()
    {
        // An unauthenticated ClaimsPrincipal has no identity and no claims
        var principal = new ClaimsPrincipal(new ClaimsIdentity());

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded,
            "Anonymous request must not pass AdminOnly policy");
    }

    [Fact]
    public async Task Scenario3_EmptyClaims_AdminOnlyPolicyFails()
    {
        // JWT present but carries no useful claims (e.g. token with only 'sub')
        var principal = BuildPrincipal(new Claim("sub", Guid.NewGuid().ToString()));

        var result = await EvaluatePolicy(principal, Policies.AdminOnly);

        Assert.False(result.Succeeded);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 4 — Admin token cannot authenticate tenant endpoints
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given an admin JWT with techcoeur_admin = true but no coeurva:tenant_role,
    /// When the ViewerOrAbove (or any tenant-scoped) policy is evaluated,
    /// Then the policy fails — the admin cannot impersonate a tenant user.
    /// </summary>
    [Fact]
    public async Task Scenario4_AdminJwt_ViewerOrAbovePolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true")
        );

        var result = await EvaluatePolicy(principal, Policies.ViewerOrAbove);

        Assert.False(result.Succeeded,
            "Admin JWT with no tenant role must not pass ViewerOrAbove policy");
    }

    [Fact]
    public async Task Scenario4_AdminJwt_OwnerOnlyPolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true")
        );

        var result = await EvaluatePolicy(principal, Policies.OwnerOnly);

        Assert.False(result.Succeeded,
            "Admin JWT must not pass OwnerOnly policy");
    }

    [Fact]
    public async Task Scenario4_AdminJwt_AccountantOrAbovePolicyFails()
    {
        var principal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true")
        );

        var result = await EvaluatePolicy(principal, Policies.AccountantOrAbove);

        Assert.False(result.Succeeded,
            "Admin JWT must not pass AccountantOrAbove policy");
    }

    /// <summary>
    /// Claims cannot be combined to forge cross-context access:
    /// a JWT with both admin and tenant claims (which Supabase would never issue)
    /// would pass both policies — but the real guard is that only one set is ever
    /// present in a genuine token. This test documents the boundary.
    /// </summary>
    [Fact]
    public async Task Scenario4_StrictSeparation_AdminClaimAloneDoesNotGrantTenantAccess()
    {
        // Real admin tokens from Supabase carry app_metadata.techcoeur_admin = true
        // and NO coeurva:tenant_role. The ViewerOrAbove policy checks tenant_role only.
        var adminOnlyPrincipal = BuildPrincipal(
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("aal", "aal2")
        );

        var adminResult  = await EvaluatePolicy(adminOnlyPrincipal, Policies.AdminOnly);
        var tenantResult = await EvaluatePolicy(adminOnlyPrincipal, Policies.ViewerOrAbove);

        Assert.True(adminResult.Succeeded,   "Admin claim grants AdminOnly");
        Assert.False(tenantResult.Succeeded, "Admin claim alone must not grant tenant access");
    }
}
