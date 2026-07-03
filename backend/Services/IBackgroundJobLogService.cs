namespace Coeurva.Api.Services;

public interface IBackgroundJobLogService
{
    Task<Guid> StartAsync(string jobType, CancellationToken cancellationToken = default);
    Task CompleteAsync(Guid logId, CancellationToken cancellationToken = default);
    Task FailAsync(Guid logId, string errorMessage, CancellationToken cancellationToken = default);
}
