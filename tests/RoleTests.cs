using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

public class RoleHierarchyTests
{
    // ── Role enum ordering ─────────────────────────────────────────────────

    [Fact]
    public void Owner_HasHighestRoleValue()
    {
        Assert.True(Role.Owner > Role.Accountant);
        Assert.True(Role.Owner > Role.Staff);
        Assert.True(Role.Owner > Role.Viewer);
    }

    [Fact]
    public void Viewer_HasLowestRoleValue()
    {
        Assert.True(Role.Viewer < Role.Staff);
        Assert.True(Role.Viewer < Role.Accountant);
        Assert.True(Role.Viewer < Role.Owner);
    }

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
    public void RoleHierarchy_MeetsMinimum(Role userRole, Role minimumRole, bool expected)
    {
        Assert.Equal(expected, userRole >= minimumRole);
    }
}

public class RoleRequirementHandlerTests
{
    private static AuthorizationHandlerContext BuildContext(Role? role, IAuthorizationRequirement requirement)
    {
        var claims = new List<Claim>();
        if (role.HasValue)
            claims.Add(new Claim(CoeurvaClaimTypes.TenantRole, role.Value.ToString()));

        var identity = new ClaimsIdentity(claims, "test");
        var principal = new ClaimsPrincipal(identity);

        return new AuthorizationHandlerContext([requirement], principal, null);
    }

    [Theory]
    [InlineData(Role.Owner,      true)]
    [InlineData(Role.Accountant, false)]
    [InlineData(Role.Staff,      false)]
    [InlineData(Role.Viewer,     false)]
    public async Task OwnerOnly_Policy(Role userRole, bool shouldSucceed)
    {
        var requirement = new RoleRequirement(Role.Owner);
        var context = BuildContext(userRole, requirement);
        var handler = new RoleRequirementHandler();

        await handler.HandleAsync(context);

        Assert.Equal(shouldSucceed, context.HasSucceeded);
    }

    [Theory]
    [InlineData(Role.Owner,      true)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Staff,      false)]
    [InlineData(Role.Viewer,     false)]
    public async Task AccountantOrAbove_Policy(Role userRole, bool shouldSucceed)
    {
        var requirement = new RoleRequirement(Role.Accountant);
        var context = BuildContext(userRole, requirement);
        var handler = new RoleRequirementHandler();

        await handler.HandleAsync(context);

        Assert.Equal(shouldSucceed, context.HasSucceeded);
    }

    [Theory]
    [InlineData(Role.Owner,      true)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Staff,      true)]
    [InlineData(Role.Viewer,     false)]
    public async Task StaffOrAbove_Policy(Role userRole, bool shouldSucceed)
    {
        var requirement = new RoleRequirement(Role.Staff);
        var context = BuildContext(userRole, requirement);
        var handler = new RoleRequirementHandler();

        await handler.HandleAsync(context);

        Assert.Equal(shouldSucceed, context.HasSucceeded);
    }

    [Theory]
    [InlineData(Role.Owner,      true)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Staff,      true)]
    [InlineData(Role.Viewer,     true)]
    public async Task ViewerOrAbove_Policy(Role userRole, bool shouldSucceed)
    {
        var requirement = new RoleRequirement(Role.Viewer);
        var context = BuildContext(userRole, requirement);
        var handler = new RoleRequirementHandler();

        await handler.HandleAsync(context);

        Assert.Equal(shouldSucceed, context.HasSucceeded);
    }

    [Fact]
    public async Task NoRoleClaim_BlocksAccess()
    {
        var requirement = new RoleRequirement(Role.Viewer);
        var context = BuildContext(null, requirement);
        var handler = new RoleRequirementHandler();

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }
}
