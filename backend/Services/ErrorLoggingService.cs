using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public class ErrorLoggingService(DapperContext dapperContext, ILogger<ErrorLoggingService> logger) : IErrorLoggingService, ICorrelatedErrorLogger
{
    public async Task LogAsync(
        Guid? tenantId,
        string errorType,
        string source,
        string message,
        string? stackTrace,
        int? httpStatus,
        CancellationToken cancellationToken = default)
        => LogAsync(tenantId, errorType, source, message, stackTrace, httpStatus, null, cancellationToken);

    public async Task LogAsync(
        Guid? tenantId,
        string errorType,
        string source,
        string message,
        string? stackTrace,
        int? httpStatus,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Redact BEFORE persisting: no token, email, TIN or account number ever lands in the log (FR-L-8).
            var safeMessage = LogRedactor.Redact(message, 1000) ?? "";
            var safeSource = LogRedactor.Redact(source, 255) ?? "";
            var fingerprint = LogRedactor.Fingerprint(errorType, source, safeMessage);
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO app_errors
                        (id, tenant_id, error_type, source, message, stack_trace, http_status, occurred_at, severity, fingerprint, correlation_id)
                    VALUES
                        (@Id, @TenantId, @ErrorType, @Source, @Message, @StackTrace, @HttpStatus, @OccurredAt, @Severity, @Fingerprint, @CorrelationId)
                    """,
                    new
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ErrorType = errorType,
                        Source = safeSource,
                        Message = safeMessage,
                        StackTrace = LogRedactor.Redact(stackTrace, 8000),
                        Severity = httpStatus is >= 500 or null ? "error" : "warning",
                        Fingerprint = fingerprint,
                        CorrelationId = correlationId,
                        HttpStatus = httpStatus,
                        OccurredAt = DateTime.UtcNow
                    },
                    cancellationToken: cancellationToken));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write app error log (type {ErrorType})", errorType);
        }
    }
}
