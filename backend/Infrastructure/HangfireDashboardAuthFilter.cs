using System.Net.Http.Headers;
using System.Text;
using Hangfire.Dashboard;

namespace Coeurva.Api.Infrastructure;

public class HangfireDashboardAuthFilter(IConfiguration configuration) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();

        var expectedUser = configuration["HANGFIRE_DASHBOARD_USER"] ?? "admin";
        var expectedPass = configuration["HANGFIRE_DASHBOARD_PASSWORD"]
            ?? throw new InvalidOperationException("HANGFIRE_DASHBOARD_PASSWORD is not configured.");

        var authHeader = httpContext.Request.Headers.Authorization.FirstOrDefault();

        if (authHeader is null || !authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            Challenge(httpContext);
            return false;
        }

        try
        {
            var credentials = Encoding.UTF8.GetString(
                Convert.FromBase64String(authHeader["Basic ".Length..].Trim()));

            var colonIndex = credentials.IndexOf(':');
            if (colonIndex < 0) { Challenge(httpContext); return false; }

            var user = credentials[..colonIndex];
            var pass = credentials[(colonIndex + 1)..];

            if (user == expectedUser && pass == expectedPass)
                return true;
        }
        catch
        {
            // malformed base64 — fall through to challenge
        }

        Challenge(httpContext);
        return false;
    }

    private static void Challenge(HttpContext context)
    {
        context.Response.StatusCode = 401;
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"Hangfire Dashboard\"";
    }
}
