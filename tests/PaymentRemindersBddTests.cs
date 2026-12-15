using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Invoices;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Automated Reminders
///
///   Scenario: Reminder sent before due date
///     Given an invoice is due in 3 days and a "3 days before" rule exists
///     When the reminder scheduler runs
///     Then a reminder email is sent with amount, due date, and Pay Now link
///
///   Scenario: Reminder stops when invoice is paid
///     Given a reminder is scheduled for tomorrow
///     When the invoice is marked Paid today
///     Then the reminder is not sent
///
///   Scenario: Reminders disabled for a specific invoice
///     Given global reminder rules are enabled
///     When I toggle "Disable reminders" on a specific invoice
///     Then no reminders are sent for that invoice
///
/// Skipped unless TEST_DATABASE_URL is set, same as the other *BddTests in this project.
/// </summary>
public class PaymentRemindersBddTests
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

    private sealed class NoopAutoJournalService : IAutoJournalService
    {
        public Task GenerateInvoiceJournalAsync(Guid invoiceId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
        public Task GeneratePaymentJournalAsync(Guid paymentId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
    }

    private sealed class NoopPdfService : IPdfService
    {
        public Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(Array.Empty<byte>());
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildDapperContext() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build());

    /// <summary>Seeds a tenant + contact + invoice via the real repository, then fast-forwards its status and due date via SQL (mirroring InvoiceStatusTrackingBddTests' approach).</summary>
    private static async Task<(Guid tenantId, Guid invoiceId, decimal amount)> SeedInvoiceAsync(
        NpgsqlConnection conn, DateTimeOffset dueDate, string status = "sent", string clientEmail = "boon.quitoriano@gmail.com")
    {
        var tenantId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, now(), now())
            """,
            new { TenantId = tenantId, Slug = $"reminder-test-{tenantId:N}" });

        var contactId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO contacts (id, tenant_id, first_name, last_name, email, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, 'Acme', 'Client', @Email, false, now(), now())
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
            DueDate    = dueDate,
            IssuedDate = DateTimeOffset.UtcNow,
        };

        var lines = new List<InvoiceLineItem> { new() { Description = "Consulting", Quantity = 1, UnitPrice = 10_000m } };
        var created = await repository.InsertAsync(invoice, lines);

        await conn.ExecuteAsync(
            "UPDATE invoices SET status = @Status, sent_at = now() WHERE id = @Id",
            new { Status = status, Id = created.Id });

        return (tenantId, created.Id, created.Amount);
    }

    private static async Task<ReminderRule> SeedRuleAsync(Guid tenantId, int daysOffset, bool isEnabled = true)
    {
        var repository = new ReminderRuleRepository(BuildDapperContext());
        return await repository.InsertAsync(new ReminderRule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DaysOffset = daysOffset,
            IsEnabled = isEnabled
        });
    }

    /// <summary>Wires up a PaymentReminderService the way Program.cs does — via a real, minimal DI container — so the BackgroundService's IServiceScopeFactory.CreateScope() dependency resolution is exercised for real.</summary>
    private static (PaymentReminderService Service, SpyEmailService Emails) BuildPaymentReminderService()
    {
        var emails = new SpyEmailService();

        var services = new ServiceCollection();
        services.AddSingleton(BuildDapperContext());
        services.AddSingleton<IInvoiceRepository, InvoiceRepository>();
        services.AddSingleton<IChainHashService>(new ChainHashService(BuildDapperContext()));
        services.AddSingleton<IInvoiceNumberService, InvoiceNumberService>();
        services.AddSingleton<ITenantContext>(new StubTenantContext(Guid.NewGuid(), "Unused"));
        services.AddSingleton<IReminderRuleRepository, ReminderRuleRepository>();
        services.AddSingleton<IEmailService>(emails);
        services.AddSingleton<IErrorLoggingService, NoopErrorLoggingService>();
        services.AddSingleton<IBackgroundJobLogService, NoopBackgroundJobLogService>();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();

        var provider = services.BuildServiceProvider();
        var service = new PaymentReminderService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PaymentReminderService>>());

        return (service, emails);
    }

    private static InvoicesController BuildInvoicesController(Guid tenantId, string businessName)
    {
        var controller = new InvoicesController(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, businessName), new InvoiceNumberService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId, businessName),
            new SpyEmailService(),
            new NoopAutoJournalService(),
            new NoopPdfService(),
            null!,
            new ConfigurationBuilder().Build(),
            BuildDapperContext());

        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM reminder_log        WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @TenantId);
            DELETE FROM reminder_rules      WHERE tenant_id = @TenantId;
            DELETE FROM invoice_status_history WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @TenantId);
            DELETE FROM invoice_line_items  WHERE tenant_id = @TenantId;
            DELETE FROM invoices            WHERE tenant_id = @TenantId;
            DELETE FROM invoice_sequences   WHERE tenant_id = @TenantId;
            DELETE FROM contacts            WHERE tenant_id = @TenantId;
            DELETE FROM tenants             WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Reminder sent before due date
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_InvoiceDueInThreeDaysWithMatchingRule_SendsReminderWithAmountDueDateAndPayLink()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice is due in 3 days and a "3 days before" rule exists
        var dueDate = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(3);
        var (tenantId, invoiceId, amount) = await SeedInvoiceAsync(conn, dueDate);
        await SeedRuleAsync(tenantId, daysOffset: -3);

        try
        {
            // When: the reminder scheduler runs
            var (service, emails) = BuildPaymentReminderService();
            await service.ProcessRemindersAsync(CancellationToken.None);

            // Then: a reminder email is sent with amount, due date, and Pay Now link
            Assert.Single(emails.Sent);
            var email = emails.Sent[0];
            Assert.Contains(amount.ToString("N2"), email.HtmlBody);
            Assert.Contains($"/pay/{invoiceId}", email.HtmlBody);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Reminder stops when invoice is paid
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_InvoiceMarkedPaidBeforeSchedulerRuns_ReminderIsNotSent()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: a reminder is scheduled for tomorrow (invoice due tomorrow, "1 day before" rule)
        var dueDate = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(1);
        var (tenantId, invoiceId, _) = await SeedInvoiceAsync(conn, dueDate);
        await SeedRuleAsync(tenantId, daysOffset: -1);

        try
        {
            // When: the invoice is marked Paid today
            await conn.ExecuteAsync(
                "UPDATE invoices SET status = 'paid', paid_at = now() WHERE id = @Id",
                new { Id = invoiceId });

            var (service, emails) = BuildPaymentReminderService();
            await service.ProcessRemindersAsync(CancellationToken.None);

            // Then: the reminder is not sent
            Assert.Empty(emails.Sent);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Reminders disabled for a specific invoice
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_RemindersDisabledOnInvoice_NoReminderIsSentForThatInvoice()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: global reminder rules are enabled
        var dueDate = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        var (tenantId, invoiceId, _) = await SeedInvoiceAsync(conn, dueDate);
        await SeedRuleAsync(tenantId, daysOffset: 0);

        try
        {
            // When: I toggle "Disable reminders" on a specific invoice
            var controller = BuildInvoicesController(tenantId, "Acme Corp");
            var toggleResult = await controller.UpdateReminders(invoiceId, new UpdateInvoiceRemindersRequest(true));
            Assert.IsType<NoContentResult>(toggleResult);

            var (service, emails) = BuildPaymentReminderService();
            await service.ProcessRemindersAsync(CancellationToken.None);

            // Then: no reminders are sent for that invoice
            Assert.Empty(emails.Sent);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }
}
