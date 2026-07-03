using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public class BackgroundJobLogService(DapperContext dapperContext, ILogger<BackgroundJobLogService> logger) : IBackgroundJobLogService
{
    public async Task<Guid> StartAsync(string jobType, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO background_job_log (id, job_type, status, started_at)
                    VALUES (@Id, @JobType, 'running', @StartedAt)
                    """,
                    new { Id = id, JobType = jobType, StartedAt = DateTime.UtcNow },
                    cancellationToken: cancellationToken));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write background_job_log start entry for {JobType}.", jobType);
        }

        return id;
    }

    public async Task CompleteAsync(Guid logId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE background_job_log SET status = 'completed', completed_at = @CompletedAt WHERE id = @Id
                    """,
                    new { Id = logId, CompletedAt = DateTime.UtcNow },
                    cancellationToken: cancellationToken));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to mark background_job_log entry {LogId} completed.", logId);
        }
    }

    public async Task FailAsync(Guid logId, string errorMessage, CancellationToken cancellationToken = default)
    {
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE background_job_log SET status = 'failed', completed_at = @CompletedAt, error_message = @ErrorMessage WHERE id = @Id
                    """,
                    new { Id = logId, CompletedAt = DateTime.UtcNow, ErrorMessage = errorMessage },
                    cancellationToken: cancellationToken));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to mark background_job_log entry {LogId} failed.", logId);
        }
    }
}
