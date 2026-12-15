using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Coeurva.Api.Authorization;

/// <summary>
/// Requires X-Admin-Api-Key header matching ADMIN_API_KEY env var.
/// Used on super-admin endpoints that operate cross-tenant.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminApiKeyAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var expected = config["ADMIN_API_KEY"];

        if (string.IsNullOrWhiteSpace(expected))
        {
            context.Result = new ObjectResult(new { error = "Admin API key not configured." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
            return;
        }

        var provided = context.HttpContext.Request.Headers["X-Admin-Api-Key"].FirstOrDefault() ?? string.Empty;

        // Constant-time comparison so response timing cannot be used to guess the key.
        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(expected));

        if (!matches)
            context.Result = new UnauthorizedObjectResult(new { error = "Invalid or missing X-Admin-Api-Key header." });
    }
}
