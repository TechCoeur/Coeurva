using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Recurring Invoices
///
///   Scenario: User creates a recurring schedule
///     Given I have a completed invoice for "RetainerCo"
///     When I set it as recurring with "Monthly" frequency
///     Then a new draft invoice auto-generates each month
///     And I receive a notification each time
///
///   Scenario: User pauses a recurring schedule
///     Given an active recurring schedule
///     When I click "Pause"
///     Then status updates to "Paused" and no new invoices are generated
///
///   Scenario: New invoice generated from the template
///     Given a recurring schedule exists
///     When the scheduler fires
///     Then a new invoice is created with an updated number and due date
///
/// Skipped unless TEST_DATABASE_URL is set, same as the other *BddTests in this project.
/// </summary>
public class RecurringInvoicesBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class StubTenantContext(Guid tenantId, string businessName) : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = tenantId, Name = businessName, Slug = "test" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => tenantId;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    private sealed class SpyEmailService : IEmailService
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class NoopBackgroundJobLogService : IBackgroundJobLogService
    {
        public Task<Guid> StartAsync(string jobType, CancellationToken cancellationToken = default) => Task.FromResult(Guid.NewGuid());
        public Task CompleteAsync(Guid logId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task FailAsync(Guid logId, string errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoopErrorLoggingService : IErrorLoggingService
    {
        public Task LogAsync(
            Guid? tenantId, string errorType, string source, string message,
            string? stackTrace, int? httpStatus, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class NoopAuditService : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildDapperContext() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build());

    /// <summary>Seeds a tenant + a "sent" template invoice via the real repository, matching a completed invoice ready to be made recurring.</summary>
    private static async Task<(Guid tenantId, Guid invoiceId, string invoiceNumber)> SeedTemplateInvoiceAsync(
        NpgsqlConnection conn, string clientEmail = "billing@retainerco.test")
    {
        var tenantId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, now(), now())
            """,
            new { TenantId = tenantId, Slug = $"recurring-test-{tenantId:N}" });

        var contactId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO contacts (id, tenant_id, first_name, last_name, email, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, 'Retainer', 'Co', @Email, false, now(), now())
            """,
            new { Id = contactId, TenantId = tenantId, Email = clientEmail });

        var tenantContext = new StubTenantContext(tenantId, "Acme Corp");
        var repository = new InvoiceRepository(
            BuildDapperContext(),
            new ChainHashService(BuildDapperContext()),
            tenantContext,
            new InvoiceNumberService());

        var invoice = new Invoice
        {
            TenantId   = tenantId,
            ClientId   = contactId,
            Currency   = "PHP",
            TaxRate    = 0m,
            DiscountAmount = 0m,
            DueDate    = DateTimeOffset.UtcNow.AddDays(14),
            IssuedDate = DateTimeOffset.UtcNow,
        };

        var lines = new List<InvoiceLineItem> { new() { Description = "Monthly retainer", Quantity = 1, UnitPrice = 25_000m } };
        var created = await repository.InsertAsync(invoice, lines);

        await conn.ExecuteAsync(
            "UPDATE invoices SET status = 'sent', sent_at = now() WHERE id = @Id",
            new { Id = created.Id });

        return (tenantId, created.Id, created.InvoiceNumber);
    }

    private static async Task<RecurringSchedule> SeedScheduleAsync(
        Guid tenantId, Guid templateInvoiceId, string frequency, DateOnly nextRunDate, string status = "active")
    {
        var repository = new RecurringScheduleRepository(BuildDapperContext());
        return await repository.InsertAsync(new RecurringSchedule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TemplateInvoiceId = templateInvoiceId,
            Frequency = frequency,
            NextRunDate = nextRunDate,
            Status = status
        });
    }

    /// <summary>Wires up a RecurringInvoiceService the way Program.cs does — via a real, minimal DI container scoped per test tenant — so the BackgroundService's IServiceScopeFactory.CreateScope() dependency resolution is exercised for real.</summary>
    private static (RecurringInvoiceService Service, SpyEmailService Emails) BuildRecurringInvoiceService(Guid tenantId, string businessName)
    {
        var emails = new SpyEmailService();

        var services = new ServiceCollection();
        services.AddSingleton(BuildDapperContext());
        services.AddSingleton<ITenantContext>(new StubTenantContext(tenantId, businessName));
        services.AddSingleton<IChainHashService>(new ChainHashService(BuildDapperContext()));
        services.AddSingleton<IInvoiceNumberService, InvoiceNumberService>();
        services.AddSingleton<IInvoiceRepository, InvoiceRepository>();
        services.AddSingleton<IRecurringScheduleRepository, RecurringScheduleRepository>();
        services.AddSingleton<IEmailService>(emails);
        services.AddSingleton<IErrorLoggingService, NoopErrorLoggingService>();
        services.AddSingleton<IBackgroundJobLogService, NoopBackgroundJobLogService>();
        services.AddLogging();

        var provider = services.BuildServiceProvider();
        var service = new RecurringInvoiceService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RecurringInvoiceService>>());

        return (service, emails);
    }

    private static RecurringController BuildRecurringController(Guid tenantId, string businessName)
    {
        var tenantContext = new StubTenantContext(tenantId, businessName);
        return new RecurringController(
            new RecurringScheduleRepository(BuildDapperContext()),
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), tenantContext, new InvoiceNumberService()),
            new NoopAuditService(),
            tenantContext,
            BuildDapperContext());
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM recurring_schedules  WHERE tenant_id = @TenantId;
            DELETE FROM invoice_status_history WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @TenantId);
            DELETE FROM invoice_line_items   WHERE tenant_id = @TenantId;
            DELETE FROM invoices             WHERE tenant_id = @TenantId;
            DELETE FROM invoice_sequences    WHERE tenant_id = @TenantId;
            DELETE FROM contacts             WHERE tenant_id = @TenantId;
            DELETE FROM tenants              WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — User creates a recurring schedule
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_SettingInvoiceAsMonthlyRecurring_AutoGeneratesDraftAndNotifies()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: I have a completed invoice for "RetainerCo"
        var (tenantId, invoiceId, _) = await SeedTemplateInvoiceAsync(conn);

        try
        {
            // When: I set it as recurring with "Monthly" frequency
            var controller = BuildRecurringController(tenantId, "Acme Corp");
            var createResult = await controller.Create(new DTOs.Recurring.CreateRecurringScheduleRequest(
                invoiceId, "monthly", DateOnly.FromDateTime(DateTime.UtcNow)));
            Assert.IsType<CreatedAtActionResult>(createResult);

            // And the scheduler fires because next_run_date is due today
            var (service, emails) = BuildRecurringInvoiceService(tenantId, "Acme Corp");
            await service.ProcessDueSchedulesAsync(CancellationToken.None);

            // Then: a new draft invoice auto-generates
            var generated = await conn.QuerySingleAsync(
                "SELECT id, status FROM invoices WHERE tenant_id = @TenantId AND id != @TemplateId",
                new { TenantId = tenantId, TemplateId = invoiceId });
            Assert.Equal("draft", (string)generated.status);

            // And I receive a notification each time
            Assert.Single(emails.Sent);
            Assert.Contains("recurring", emails.Sent[0].Subject, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-89 — Two workers running the job at once generate one invoice
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Concurrent_GenerationRuns_ForSameDueSchedule_YieldExactlyOneInvoice()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedTemplateInvoiceAsync(conn);

        try
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var schedule = await SeedScheduleAsync(tenantId, invoiceId, "monthly", today);

            var (workerA, _) = BuildRecurringInvoiceService(tenantId, "Acme Corp");
            var (workerB, _) = BuildRecurringInvoiceService(tenantId, "Acme Corp");
            await Task.WhenAll(
                workerA.ProcessDueSchedulesAsync(CancellationToken.None),
                workerB.ProcessDueSchedulesAsync(CancellationToken.None));

            var generated = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM invoices WHERE tenant_id = @TenantId AND id != @TemplateId",
                new { TenantId = tenantId, TemplateId = invoiceId });
            Assert.Equal(1, generated);

            var nextRun = await conn.ExecuteScalarAsync<DateTime>(
                "SELECT next_run_date FROM recurring_schedules WHERE id = @Id", new { schedule.Id });
            Assert.Equal(today.AddMonths(1), DateOnly.FromDateTime(nextRun));

            // A later run in the same period must not generate again.
            await workerA.ProcessDueSchedulesAsync(CancellationToken.None);
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM invoices WHERE tenant_id = @TenantId AND id != @TemplateId",
                new { TenantId = tenantId, TemplateId = invoiceId }));
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — User pauses a recurring schedule
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_PausingSchedule_StopsFurtherGeneration()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an active recurring schedule
        var (tenantId, invoiceId, _) = await SeedTemplateInvoiceAsync(conn);
        var schedule = await SeedScheduleAsync(tenantId, invoiceId, "monthly", DateOnly.FromDateTime(DateTime.UtcNow));

        try
        {
            // When: I click "Pause"
            var controller = BuildRecurringController(tenantId, "Acme Corp");
            var updateResult = await controller.Update(schedule.Id, new DTOs.Recurring.UpdateRecurringScheduleRequest("paused", null));
            Assert.IsType<NoContentResult>(updateResult);

            // Then: status updates to "Paused" ...
            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM recurring_schedules WHERE id = @Id", new { Id = schedule.Id });
            Assert.Equal("paused", status);

            // ... and no new invoices are generated even though next_run_date is due
            var (service, _) = BuildRecurringInvoiceService(tenantId, "Acme Corp");
            await service.ProcessDueSchedulesAsync(CancellationToken.None);

            var invoiceCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM invoices WHERE tenant_id = @TenantId", new { TenantId = tenantId });
            Assert.Equal(1, invoiceCount); // only the original template invoice
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — New invoice generated from the template
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_SchedulerFires_GeneratesInvoiceWithNewNumberAndDueDateAndAdvancesSchedule()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: a recurring schedule exists
        var (tenantId, invoiceId, templateNumber) = await SeedTemplateInvoiceAsync(conn);
        var schedule = await SeedScheduleAsync(tenantId, invoiceId, "monthly", DateOnly.FromDateTime(DateTime.UtcNow));

        try
        {
            // When: the scheduler fires
            var (service, _) = BuildRecurringInvoiceService(tenantId, "Acme Corp");
            await service.ProcessDueSchedulesAsync(CancellationToken.None);

            // Then: a new invoice is created with an updated (different) number and due date
            var generated = await conn.QuerySingleAsync(
                "SELECT invoice_number, due_date FROM invoices WHERE tenant_id = @TenantId AND id != @TemplateId",
                new { TenantId = tenantId, TemplateId = invoiceId });

            Assert.NotEqual(templateNumber, (string)generated.invoice_number);
            Assert.NotNull(generated.due_date);

            // And the schedule's next_run_date advances so the same invoice isn't regenerated tomorrow
            var nextRunDate = await conn.ExecuteScalarAsync<DateTime>(
                "SELECT next_run_date FROM recurring_schedules WHERE id = @Id", new { Id = schedule.Id });
            Assert.True(DateOnly.FromDateTime(nextRunDate) > schedule.NextRunDate);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }
}
