using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

/// <summary>
/// Daily job that generates draft invoices from active recurring schedules.
/// Runs at 06:00 PHT (22:00 UTC the prior day) since Render hosts run in UTC.
/// </summary>
public class RecurringInvoiceService(IServiceScopeFactory scopeFactory, ILogger<RecurringInvoiceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow), stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await ProcessDueSchedulesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Recurring invoice generation run failed.");
                using var errorScope = scopeFactory.CreateScope();
                var errorLoggingService = errorScope.ServiceProvider.GetRequiredService<IErrorLoggingService>();
                await errorLoggingService.LogAsync(null, ex.GetType().Name, nameof(RecurringInvoiceService), ex.Message, ex.StackTrace, null, stoppingToken);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one generation pass immediately. Public so tests can exercise it without the PeriodicTimer loop.</summary>
    public async Task ProcessDueSchedulesAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var scheduleRepository = scope.ServiceProvider.GetRequiredService<IRecurringScheduleRepository>();
        var invoiceRepository = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
        var dapperContext = scope.ServiceProvider.GetRequiredService<DapperContext>();
        var errorLoggingService = scope.ServiceProvider.GetRequiredService<IErrorLoggingService>();
        var backgroundJobLogService = scope.ServiceProvider.GetRequiredService<IBackgroundJobLogService>();

        var jobLogId = await backgroundJobLogService.StartAsync(nameof(RecurringInvoiceService), cancellationToken);
        var failures = 0;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var dueSchedules = await scheduleRepository.GetDueAsync(today, cancellationToken);

        foreach (var schedule in dueSchedules)
        {
            try
            {
                await GenerateInvoiceForScheduleAsync(schedule, scheduleRepository, invoiceRepository, emailService, dapperContext, cancellationToken);
            }
            catch (Exception ex)
            {
                failures++;
                logger.LogError(ex, "Failed to generate recurring invoice for schedule {ScheduleId}.", schedule.Id);
                await errorLoggingService.LogAsync(schedule.TenantId, ex.GetType().Name, nameof(RecurringInvoiceService), ex.Message, ex.StackTrace, null, cancellationToken);
            }
        }

        if (failures == 0)
            await backgroundJobLogService.CompleteAsync(jobLogId, cancellationToken);
        else
            await backgroundJobLogService.FailAsync(jobLogId, $"{failures} schedule(s) failed.", cancellationToken);
    }

    private async Task GenerateInvoiceForScheduleAsync(
        RecurringSchedule schedule,
        IRecurringScheduleRepository scheduleRepository,
        IInvoiceRepository invoiceRepository,
        IEmailService emailService,
        DapperContext dapperContext,
        CancellationToken cancellationToken)
    {
        // Claim the schedule and generate + advance in ONE transaction (CRVA-89): a concurrent worker skips the locked row,
        // and a crash before commit rolls the invoice back too, so the next run can't produce a duplicate.
        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var claimed = await scheduleRepository.ClaimDueAsync(schedule.Id, schedule.NextRunDate, conn, tx, cancellationToken);
        if (claimed is null)
        {
            logger.LogInformation("Recurring schedule {ScheduleId} was already claimed or processed; skipping.", schedule.Id);
            return;
        }

        var template = await invoiceRepository.GetByIdWithLinesAsync(claimed.TemplateInvoiceId, claimed.TenantId, cancellationToken);
        if (template is null)
        {
            logger.LogWarning("Recurring schedule {ScheduleId} references missing template invoice {InvoiceId}.",
                claimed.Id, claimed.TemplateInvoiceId);
            return;
        }

        var newInvoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = claimed.TenantId,
            ClientId = template.ClientId,
            Currency = template.Currency,
            TaxRate = template.TaxRate,
            DiscountAmount = template.DiscountAmount,
            DueDate = ComputeDueDate(claimed.Frequency),
            Notes = template.Notes,
            IssuedDate = DateTimeOffset.UtcNow,
            CreatedBy = template.CreatedBy
        };

        var lines = template.LineItems.Select(l => new InvoiceLineItem
        {
            Description = l.Description,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice
        }).ToList();

        var created = await invoiceRepository.InsertAsync(newInvoice, lines, conn, tx, cancellationToken);

        var nextRunDate = ComputeNextRunDate(claimed.NextRunDate, claimed.Frequency);
        await scheduleRepository.AdvanceNextRunDateAsync(claimed.Id, nextRunDate, conn, tx, cancellationToken);
        await tx.CommitAsync(cancellationToken);

        var contactEmail = await conn.ExecuteScalarAsync<string?>(
            new CommandDefinition(
                """
                SELECT c.email
                FROM contacts c
                WHERE c.id = @ClientId AND c.tenant_id = @TenantId AND c.is_deleted = false
                """,
                new { ClientId = created.ClientId, TenantId = created.TenantId },
                cancellationToken: cancellationToken));

        if (!string.IsNullOrWhiteSpace(contactEmail))
        {
            await emailService.SendAsync(new EmailMessage(
                To: contactEmail,
                Subject: $"New recurring invoice {created.InvoiceNumber} generated",
                HtmlBody: $"""
                    <p>A new draft invoice <strong>{created.InvoiceNumber}</strong> for
                    <strong>{created.Currency} {created.Amount:N2}</strong> has been generated from your recurring schedule.</p>
                    """
            ), cancellationToken);
        }

        logger.LogInformation(
            "Generated invoice {InvoiceNumber} ({InvoiceId}) from recurring schedule {ScheduleId}; next run {NextRunDate}.",
            created.InvoiceNumber, created.Id, schedule.Id, nextRunDate);
    }

    private static DateTimeOffset ComputeDueDate(string frequency) =>
        frequency switch
        {
            "weekly" => DateTimeOffset.UtcNow.AddDays(7),
            "monthly" => DateTimeOffset.UtcNow.AddMonths(1),
            "quarterly" => DateTimeOffset.UtcNow.AddMonths(3),
            "annually" => DateTimeOffset.UtcNow.AddYears(1),
            _ => DateTimeOffset.UtcNow.AddMonths(1)
        };

    private static DateOnly ComputeNextRunDate(DateOnly current, string frequency) =>
        frequency switch
        {
            "weekly" => current.AddDays(7),
            "monthly" => current.AddMonths(1),
            "quarterly" => current.AddMonths(3),
            "annually" => current.AddYears(1),
            _ => current.AddMonths(1)
        };

    private static TimeSpan GetDelayUntilNextRun(DateTimeOffset now)
    {
        // 06:00 PHT == 22:00 UTC the prior day.
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, 22, 0, 0, TimeSpan.Zero);
        if (next <= now)
            next = next.AddDays(1);

        return next - now;
    }
}
