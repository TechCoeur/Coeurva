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
            var tenant = tenantContext.HasTenant ? tenantContext.TenantId : null;
            var status = context.Response.HasStarted ? (int?)null : StatusCodes.Status500InternalServerError;
            if (errorLoggingService is ICorrelatedErrorLogger correlated)
                await correlated.LogAsync(tenant, ex.GetType().Name, context.Request.Path, ex.Message, ex.StackTrace, status, context.TraceIdentifier);
            else
                await errorLoggingService.LogAsync(tenant, ex.GetType().Name, context.Request.Path, ex.Message, ex.StackTrace, status);

            throw;
        }
    }
}
