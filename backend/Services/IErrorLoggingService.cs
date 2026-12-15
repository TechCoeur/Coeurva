namespace Coeurva.Api.Services;

public interface IErrorLoggingService
{
    Task LogAsync(
        Guid? tenantId,
        string errorType,
        string source,
        string message,
        string? stackTrace,
        int? httpStatus,
        CancellationToken cancellationToken = default);
}

/// <summary>Optional capability: persists a request correlation id with the error (CRVA-101). Kept separate so existing implementations/fakes of IErrorLoggingService are unaffected.</summary>
public interface ICorrelatedErrorLogger
{
    Task LogAsync(Guid? tenantId, string errorType, string source, string message, string? stackTrace, int? httpStatus, string? correlationId, CancellationToken cancellationToken = default);
}
