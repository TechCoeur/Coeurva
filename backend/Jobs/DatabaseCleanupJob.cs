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

        // Email send-guard rows only matter inside the duplicate window (CRVA-91); keep a week for diagnostics.
        var emailCutoff = DateTime.UtcNow.AddDays(-7);
        var emailsDeleted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM public.email_log WHERE sent_at < {emailCutoff}");
        logger.LogInformation("DatabaseCleanupJob deleted {Count} email_log rows older than {Cutoff:u}",
            emailsDeleted, emailCutoff);

        // Error Log (90 days) and Activity Log (365 days) retention — CRVA-101 OQ-L-1 defaults.
        var errorsCutoff = DateTime.UtcNow.AddDays(-90);
        var errorsDeleted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM public.app_errors WHERE occurred_at < {errorsCutoff}");
        logger.LogInformation("DatabaseCleanupJob deleted {Count} app_errors older than {Cutoff:u}", errorsDeleted, errorsCutoff);

        // The activity log is append-only; the trigger allows DELETE only inside this transaction's retention flag.
        var activityCutoff = DateTime.UtcNow.AddDays(-365);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('coeurva.retention', 'on', true)");
            var activityDeleted = await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM public.admin_activity_logs WHERE occurred_at < {activityCutoff}");
            await tx.CommitAsync();
            logger.LogInformation("DatabaseCleanupJob deleted {Count} admin_activity_logs older than {Cutoff:u}", activityDeleted, activityCutoff);
        }
    }
}
