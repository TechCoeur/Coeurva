using Coeurva.Api.Entities;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Authorization;

public record RoleRequirement(Role MinimumRole) : IAuthorizationRequirement;

public class RoleRequirementHandler : AuthorizationHandler<RoleRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RoleRequirement requirement)
    {
        var roleClaim = context.User.FindFirst(CoeurvaClaimTypes.TenantRole)?.Value;

        if (roleClaim is not null && Enum.TryParse<Role>(roleClaim, out var userRole))
        {
            if (userRole >= requirement.MinimumRole)
                context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Succeeds only when the caller holds one of an explicit set of roles (not a minimum rank).</summary>
public record AnyOfRolesRequirement(params Role[] Roles) : IAuthorizationRequirement;

public class AnyOfRolesRequirementHandler : AuthorizationHandler<AnyOfRolesRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AnyOfRolesRequirement requirement)
    {
        var roleClaim = context.User.FindFirst(CoeurvaClaimTypes.TenantRole)?.Value;

        if (roleClaim is not null
            && Enum.TryParse<Role>(roleClaim, out var userRole)
            && requirement.Roles.Contains(userRole))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
