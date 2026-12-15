using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Jobs;

public class DatabaseCleanupJob(AppDbContext db, ILogger<DatabaseCleanupJob> logger)
{
    // Removes audit log entries older than 90 days to keep the table manageable
    public async Task ExecuteAsync()
    {
        var cutoff = DateTime.UtcNow.AddDays(-90);

        var deleted = await db.AuditLogs
            .Where(a => a.CreatedAt < cutoff)
            .ExecuteDeleteAsync();

        logger.LogInformation("DatabaseCleanupJob deleted {Count} audit log entries older than {Cutoff:yyyy-MM-dd}",
            deleted, cutoff);

        // Idempotency-Key records only need to outlive a client's retry window (CRVA-87).
        var keysCutoff = DateTime.UtcNow.AddHours(-48);
        var keysDeleted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM public.idempotency_keys WHERE created_at < {keysCutoff}");
        logger.LogInformation("DatabaseCleanupJob deleted {Count} idempotency keys older than {Cutoff:u}",
            keysDeleted, keysCutoff);
    }
}
