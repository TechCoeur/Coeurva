using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Authorization;

public class AdminRequirement : IAuthorizationRequirement { }

public class AdminRequirementHandler : AuthorizationHandler<AdminRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AdminRequirement requirement)
    {
        var claim = context.User.FindFirst(CoeurvaClaimTypes.TechcoeurAdmin);
        if (claim?.Value == "true" || claim?.Value == "True")
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
