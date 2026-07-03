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
