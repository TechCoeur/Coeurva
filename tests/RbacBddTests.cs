using System.Reflection;
using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Role-Based Access Control
///
///   Scenario 1 — Staff cannot access financial reports
///     Given a user with the Staff role
///     When they request a resource protected by AccountantOrAbove
///     Then the authorization handler denies access (would yield HTTP 403)
///
///   Scenario 2 — Viewer cannot create an invoice
///     Given a user with the Viewer role
///     When POST /invoices is evaluated against AccountantOrAbove policy
///     Then the authorization handler denies access (HTTP 403)
///     And InvoicesController.Create carries [Authorize(Policy = "AccountantOrAbove")]
///
///   Scenario 3 — Accountant cannot access billing settings
///     Given a user with the Accountant role
///     When they request a resource protected by OwnerOnly
///     Then the authorization handler denies access (would yield HTTP 403)
///
///   Scenario 4 — Owner has full access
///     Given a user with the Owner role
///     Then all four policies (OwnerOnly, AccountantOrAbove, StaffOrAbove, ViewerOrAbove) succeed
///     And InvoicesController.Create, SettingsController.UpdateProfile, and SettingsController.UploadLogo
///         all carry the expected [Authorize(Policy = ...)] attributes
/// </summary>
public class RbacBddTests
{
    // ── Shared infrastructure ─────────────────────────────────────────────────

    private static AuthorizationHandlerContext BuildContext(Role? role, IAuthorizationRequirement requirement)
    {
        var claims = new List<Claim>();
        if (role.HasValue)
            claims.Add(new Claim(CoeurvaClaimTypes.TenantRole, role.Value.ToString()));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        return new AuthorizationHandlerContext([requirement], principal, null);
    }

    private static async Task<bool> Evaluate(Role? role, Role minimumRole)
    {
        var requirement = new RoleRequirement(minimumRole);
        var context = BuildContext(role, requirement);
        await new RoleRequirementHandler().HandleAsync(context);
        return context.HasSucceeded;
    }

    /// <summary>
    /// Returns the [Authorize] attribute on a specific method, or null if absent.
    /// </summary>
    private static AuthorizeAttribute? GetAuthorizeAttr(Type controller, string methodName)
    {
        return controller
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public)
            ?.GetCustomAttribute<AuthorizeAttribute>();
    }

    // ── Scenario 1 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Staff_CannotAccess_AccountantOrAbove_Resource()
    {
        // Given: Staff role
        // When: evaluated against AccountantOrAbove (minimum = Accountant)
        var allowed = await Evaluate(Role.Staff, Role.Accountant);

        // Then: access denied
        Assert.False(allowed);
    }

    [Fact]
    public async Task Staff_CannotAccess_OwnerOnly_Resource()
    {
        var allowed = await Evaluate(Role.Staff, Role.Owner);
        Assert.False(allowed);
    }

    // ── Scenario 2 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Viewer_CannotCreate_Invoice_Authorization()
    {
        // Given: Viewer role
        // When: POST /invoices evaluated against AccountantOrAbove
        var allowed = await Evaluate(Role.Viewer, Role.Accountant);

        // Then: denied — HTTP layer would return 403
        Assert.False(allowed);
    }

    [Fact]
    public void InvoicesController_Create_HasAccountantOrAbovePolicy()
    {
        // Verify the controller action carries the correct [Authorize] attribute
        // so the policy evaluation in Scenario 2 is wired to the real endpoint.
        var attr = GetAuthorizeAttr(typeof(InvoicesController), "Create");

        Assert.NotNull(attr);
        Assert.Equal(Policies.AccountantOrAbove, attr.Policy);
    }

    [Fact]
    public void InvoicesController_SoftDelete_HasAccountantOrAbovePolicy()
    {
        var attr = GetAuthorizeAttr(typeof(InvoicesController), "SoftDelete");

        Assert.NotNull(attr);
        Assert.Equal(Policies.AccountantOrAbove, attr.Policy);
    }

    // ── Scenario 3 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Accountant_CannotAccess_BillingSettings_Authorization()
    {
        // Given: Accountant role
        // When: evaluated against OwnerOnly (billing/team management)
        var allowed = await Evaluate(Role.Accountant, Role.Owner);

        // Then: denied
        Assert.False(allowed);
    }

    [Fact]
    public void SettingsController_UpdateProfile_HasOwnerOnlyPolicy()
    {
        var attr = GetAuthorizeAttr(typeof(SettingsController), "UpdateProfile");

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    [Fact]
    public void SettingsController_UploadLogo_HasOwnerOnlyPolicy()
    {
        var attr = GetAuthorizeAttr(typeof(SettingsController), "UploadLogo");

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    // ── Scenario 4 ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Role.Owner)]
    public async Task Owner_CanAccess_AllPolicies(Role role)
    {
        Assert.True(await Evaluate(role, Role.Owner),      "OwnerOnly");
        Assert.True(await Evaluate(role, Role.Accountant), "AccountantOrAbove");
        Assert.True(await Evaluate(role, Role.Staff),      "StaffOrAbove");
        Assert.True(await Evaluate(role, Role.Viewer),     "ViewerOrAbove");
    }

    [Fact]
    public void InvoicesController_ClassLevel_HasViewerOrAbovePolicy()
    {
        // GET /invoices inherits the class-level [Authorize] — Owner and all roles can reach it
        var attr = typeof(InvoicesController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.ViewerOrAbove, attr.Policy);
    }

    [Fact]
    public void JournalEntriesController_Create_HasAccountantOrAbovePolicy()
    {
        var attr = GetAuthorizeAttr(typeof(JournalEntriesController), "Create");

        Assert.NotNull(attr);
        Assert.Equal(Policies.AccountantOrAbove, attr.Policy);
    }

    // ── Full role matrix ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(Role.Owner,      Role.Owner,      true)]
    [InlineData(Role.Owner,      Role.Accountant, true)]
    [InlineData(Role.Owner,      Role.Staff,      true)]
    [InlineData(Role.Owner,      Role.Viewer,     true)]
    [InlineData(Role.Accountant, Role.Owner,      false)]
    [InlineData(Role.Accountant, Role.Accountant, true)]
    [InlineData(Role.Accountant, Role.Staff,      true)]
    [InlineData(Role.Accountant, Role.Viewer,     true)]
    [InlineData(Role.Staff,      Role.Owner,      false)]
    [InlineData(Role.Staff,      Role.Accountant, false)]
    [InlineData(Role.Staff,      Role.Staff,      true)]
    [InlineData(Role.Staff,      Role.Viewer,     true)]
    [InlineData(Role.Viewer,     Role.Owner,      false)]
    [InlineData(Role.Viewer,     Role.Accountant, false)]
    [InlineData(Role.Viewer,     Role.Staff,      false)]
    [InlineData(Role.Viewer,     Role.Viewer,     true)]
    public async Task FullRoleMatrix(Role userRole, Role minimum, bool expected)
    {
        Assert.Equal(expected, await Evaluate(userRole, minimum));
    }
}
