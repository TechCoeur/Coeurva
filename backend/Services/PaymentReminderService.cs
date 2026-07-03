using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Dapper;

namespace Coeurva.Api.Services;

/// <summary>
/// Daily job that emails payment reminders for invoices matching each tenant's active reminder rules.
/// Runs at 08:00 PHT (00:00 UTC) since Render hosts run in UTC.
/// </summary>
public class PaymentReminderService(IServiceScopeFactory scopeFactory, ILogger<PaymentReminderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow), stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await ProcessRemindersAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Payment reminder run failed.");
                using var errorScope = scopeFactory.CreateScope();
                var errorLoggingService = errorScope.ServiceProvider.GetRequiredService<IErrorLoggingService>();
                await errorLoggingService.LogAsync(null, ex.GetType().Name, nameof(PaymentReminderService), ex.Message, ex.StackTrace, null, stoppingToken);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one reminder pass immediately. Public so tests can exercise it without the PeriodicTimer loop.</summary>
    public async Task ProcessRemindersAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var reminderRuleRepository = scope.ServiceProvider.GetRequiredService<IReminderRuleRepository>();
        var invoiceRepository = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var dapperContext = scope.ServiceProvider.GetRequiredService<DapperContext>();
        var errorLoggingService = scope.ServiceProvider.GetRequiredService<IErrorLoggingService>();
        var backgroundJobLogService = scope.ServiceProvider.GetRequiredService<IBackgroundJobLogService>();

        var jobLogId = await backgroundJobLogService.StartAsync(nameof(PaymentReminderService), cancellationToken);
        var failures = 0;

        var rules = await reminderRuleRepository.GetAllEnabledAsync(cancellationToken);

        foreach (var rule in rules)
        {
            IEnumerable<Entities.Invoice> dueInvoices;
            try
            {
                dueInvoices = await invoiceRepository.GetDueForReminderAsync(rule.TenantId, rule.DaysOffset, cancellationToken);
            }
            catch (Exception ex)
            {
                failures++;
                logger.LogError(ex, "Failed to query due invoices for reminder rule {RuleId}.", rule.Id);
                await errorLoggingService.LogAsync(rule.TenantId, ex.GetType().Name, nameof(PaymentReminderService), ex.Message, ex.StackTrace, null, cancellationToken);
                continue;
            }

            foreach (var invoice in dueInvoices)
            {
                try
                {
                    if (await reminderRuleRepository.HasBeenSentAsync(invoice.Id, rule.Id, cancellationToken))
                        continue;

                    using var connection = dapperContext.CreateConnection();
                    var contactEmail = await connection.ExecuteScalarAsync<string?>(
                        new CommandDefinition(
                            """
                            SELECT c.email
                            FROM contacts c
                            WHERE c.id = @ClientId AND c.tenant_id = @TenantId AND c.is_deleted = false
                            """,
                            new { ClientId = invoice.ClientId, TenantId = invoice.TenantId },
                            cancellationToken: cancellationToken));

                    if (string.IsNullOrWhiteSpace(contactEmail))
                    {
                        logger.LogWarning("Skipping reminder for invoice {InvoiceId}: no email on file.", invoice.Id);
                        continue;
                    }

                    var frontendUrl = configuration["FRONTEND_URL"]?.TrimEnd('/') ?? "https://app.coeurva.com";
                    var payUrl = $"{frontendUrl}/pay/{invoice.Id}";
                    var timing = rule.DaysOffset < 0
                        ? $"is due in {Math.Abs(rule.DaysOffset)} day(s)"
                        : rule.DaysOffset == 0
                            ? "is due today"
                            : $"was due {rule.DaysOffset} day(s) ago";

                    await emailService.SendAsync(new EmailMessage(
                        To: contactEmail,
                        Subject: $"Payment reminder: Invoice {invoice.InvoiceNumber}",
                        HtmlBody: $"""
                            <p>This is a reminder that invoice <strong>{invoice.InvoiceNumber}</strong>
                            for <strong>{invoice.Currency} {invoice.OutstandingBalance:N2}</strong> {timing}.</p>
                            <p><a href="{payUrl}">Pay now</a></p>
                            """
                    ), cancellationToken);

                    await reminderRuleRepository.LogSentAsync(invoice.Id, rule.Id, cancellationToken);

                    logger.LogInformation(
                        "Sent payment reminder for invoice {InvoiceId} under rule {RuleId} (offset {DaysOffset}).",
                        invoice.Id, rule.Id, rule.DaysOffset);
                }
                catch (Exception ex)
                {
                    failures++;
                    logger.LogError(ex, "Failed to send reminder for invoice {InvoiceId} under rule {RuleId}.", invoice.Id, rule.Id);
                    await errorLoggingService.LogAsync(invoice.TenantId, ex.GetType().Name, nameof(PaymentReminderService), ex.Message, ex.StackTrace, null, cancellationToken);
                }
            }
        }

        if (failures == 0)
            await backgroundJobLogService.CompleteAsync(jobLogId, cancellationToken);
        else
            await backgroundJobLogService.FailAsync(jobLogId, $"{failures} failure(s) during run.", cancellationToken);
    }

    private static TimeSpan GetDelayUntilNextRun(DateTimeOffset now)
    {
        // 08:00 PHT == 00:00 UTC.
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        if (next <= now)
            next = next.AddDays(1);

        return next - now;
    }
}
