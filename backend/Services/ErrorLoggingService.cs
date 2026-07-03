using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public class ErrorLoggingService(DapperContext dapperContext, ILogger<ErrorLoggingService> logger) : IErrorLoggingService
{
    public async Task LogAsync(
        Guid? tenantId,
        string errorType,
        string source,
        string message,
        string? stackTrace,
        int? httpStatus,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO app_errors
                        (id, tenant_id, error_type, source, message, stack_trace, http_status, occurred_at)
                    VALUES
                        (@Id, @TenantId, @ErrorType, @Source, @Message, @StackTrace, @HttpStatus, @OccurredAt)
                    """,
                    new
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ErrorType = errorType,
                        Source = source,
                        Message = message,
                        StackTrace = stackTrace,
                        HttpStatus = httpStatus,
                        OccurredAt = DateTime.UtcNow
                    },
                    cancellationToken: cancellationToken));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write app error log for {Source}: {Message}", source, message);
        }
    }
}
