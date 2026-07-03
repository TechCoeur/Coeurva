using Coeurva.Api.Services;

namespace Coeurva.Api.Middleware;

/// <summary>
/// Catches unhandled exceptions, logs them to app_errors via <see cref="IErrorLoggingService"/>,
/// then re-throws so Serilog/Sentry and the default developer exception page still see them.
/// </summary>
public class ExceptionHandlingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IErrorLoggingService errorLoggingService, ITenantContext tenantContext)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            await errorLoggingService.LogAsync(
                tenantContext.HasTenant ? tenantContext.TenantId : null,
                ex.GetType().Name,
                context.Request.Path,
                ex.Message,
                ex.StackTrace,
                context.Response.HasStarted ? null : StatusCodes.Status500InternalServerError);

            throw;
        }
    }
}
