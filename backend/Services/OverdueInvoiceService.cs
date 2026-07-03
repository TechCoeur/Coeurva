using Coeurva.Api.Infrastructure;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

/// <summary>
/// Daily sweep that flips sent/viewed invoices past their due date to 'overdue'.
/// </summary>
public class OverdueInvoiceService(
    DapperContext dapperContext,
    IErrorLoggingService errorLoggingService,
    IBackgroundJobLogService backgroundJobLogService,
    ILogger<OverdueInvoiceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow), stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await ProcessOverdueInvoicesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Overdue invoice sweep failed.");
                await errorLoggingService.LogAsync(null, ex.GetType().Name, nameof(OverdueInvoiceService), ex.Message, ex.StackTrace, null, stoppingToken);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one sweep immediately. Public so tests can exercise the sweep without the PeriodicTimer loop.</summary>
    public async Task ProcessOverdueInvoicesAsync(CancellationToken cancellationToken)
    {
        var jobLogId = await backgroundJobLogService.StartAsync(nameof(OverdueInvoiceService), cancellationToken);
        try
        {
            await RunSweepAsync(cancellationToken);
            await backgroundJobLogService.CompleteAsync(jobLogId, cancellationToken);
        }
        catch (Exception ex)
        {
            await backgroundJobLogService.FailAsync(jobLogId, ex.Message, cancellationToken);
            throw;
        }
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var updated = await conn.QueryAsync<Guid>(
            new CommandDefinition(
                """
                WITH due AS (
                    SELECT id, status
                    FROM invoices
                    WHERE due_date < CURRENT_DATE AND status IN ('sent', 'viewed')
                ),
                marked AS (
                    UPDATE invoices i
                    SET status = 'overdue', updated_at = NOW()
                    FROM due
                    WHERE i.id = due.id
                    RETURNING i.id, due.status AS old_status
                ),
                logged AS (
                    INSERT INTO invoice_status_history (id, invoice_id, old_status, new_status, changed_at, changed_by)
                    SELECT gen_random_uuid(), id, old_status, 'overdue', NOW(), NULL
                    FROM marked
                    RETURNING invoice_id
                )
                SELECT invoice_id FROM logged
                """,
                transaction: tx, cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        var invoiceIds = updated.ToList();
        logger.LogInformation("Overdue invoice sweep marked {Count} invoice(s) as overdue: {InvoiceIds}",
            invoiceIds.Count, invoiceIds);
    }

    private static TimeSpan GetDelayUntilNextRun(DateTimeOffset now)
    {
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, 1, 0, 0, TimeSpan.Zero);
        if (next <= now)
            next = next.AddDays(1);

        return next - now;
    }
}
