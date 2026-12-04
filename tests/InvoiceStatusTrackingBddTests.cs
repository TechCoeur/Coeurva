using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Invoice Status Tracking
///
///   Scenario: Status updates to Viewed when client opens the link
///     Given an invoice has status "Sent"
///     When the client opens /pay/{invoiceId}
///     Then the status updates to "Viewed" in real-time for the sender
///
///   Scenario: Status updates to Overdue automatically
///     Given an invoice is "Sent" and the due date was yesterday
///     When the background job runs
///     Then the status updates to "Overdue" and an overdue alert appears
///
///   Scenario: Status updates to Paid on payment confirmation
///     Given an invoice has status "Sent"
///     When a confirmed PayMongo payment webhook is received
///     Then status updates to "Paid" with paid_at timestamp
///
/// The "real-time for the sender" and "overdue alert appears" halves of scenarios
/// 1 and 2 are UI concerns covered separately (InvoiceList's Supabase Realtime
/// subscription, and the existing OverdueAlerts dashboard component/tests).
/// Here we verify the server-side state transition each of those UI behaviors
/// depends on. Skipped unless TEST_DATABASE_URL is set, same as the other
/// *BddTests in this project.
/// </summary>
public class InvoiceStatusTrackingBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    private const string WebhookSecret = "whsec_test_secret";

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

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildDapperContext() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build());

    private static IConfiguration BuildWebhookConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PAYMONGO_WEBHOOK_SECRET"] = WebhookSecret })
            .Build();

    /// <summary>Seeds a tenant + draft invoice via the real repository, then fast-forwards its status straight to "sent" via SQL (bypassing email/PDF concerns not relevant to these scenarios).</summary>
    private static async Task<(Guid tenantId, Guid invoiceId)> SeedInvoiceAsync(
        NpgsqlConnection conn, string status, DateTimeOffset? dueDate = null)
    {
        var tenantId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, now(), now())
            """,
            new { TenantId = tenantId, Slug = $"status-test-{tenantId:N}" });

        await new ChartOfAccountsSeeder(BuildDapperContext()).SeedAsync(tenantId);

        var tenantContext = new StubTenantContext(tenantId, "Acme Corp");
        var repository = new InvoiceRepository(
            BuildDapperContext(),
            new ChainHashService(BuildDapperContext()),
            tenantContext,
            new InvoiceNumberService());

        var invoice = new Invoice
        {
            TenantId   = tenantId,
            Currency   = "PHP",
            TaxRate    = 0m,
            DiscountAmount = 0m,
            DueDate    = dueDate ?? DateTimeOffset.UtcNow.AddDays(14),
            IssuedDate = DateTimeOffset.UtcNow,
        };

        var lines = new List<InvoiceLineItem> { new() { Description = "Consulting", Quantity = 1, UnitPrice = 15_000m } };
        var created = await repository.InsertAsync(invoice, lines);

        if (status != "draft")
        {
            await conn.ExecuteAsync(
                "UPDATE invoices SET status = @Status, sent_at = now() WHERE id = @Id",
                new { Status = status, Id = created.Id });
        }

        return (tenantId, created.Id);
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM journal_entry_lines WHERE tenant_id = @TenantId;
            DELETE FROM journal_entries     WHERE tenant_id = @TenantId;
            DELETE FROM payments            WHERE tenant_id = @TenantId;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @TenantId;
            DELETE FROM invoice_status_history WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @TenantId);
            DELETE FROM invoice_line_items WHERE tenant_id = @TenantId;
            DELETE FROM invoices           WHERE tenant_id = @TenantId;
            DELETE FROM invoice_sequences  WHERE tenant_id = @TenantId;
            DELETE FROM tenants            WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    private static InvoicesController BuildInvoicesController(Guid tenantId, string businessName)
    {
        var controller = new InvoicesController(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, businessName), new InvoiceNumberService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId, businessName),
            new NoopEmailService(),
            new NoopAutoJournalService(),
            new NoopPdfService(),
            null!,
            new ConfigurationBuilder().Build(),
            BuildDapperContext());

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "Test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return controller;
    }

    private static PayMongoWebhookController BuildWebhookController(string? body = null, string? signatureHeader = null)
    {
        var controller = new PayMongoWebhookController(BuildWebhookConfiguration(), BuildDapperContext(), new PaymentRecorder(new AutoJournalService(new LedgerService(BuildDapperContext()))), NullLogger<PayMongoWebhookController>.Instance);

        var httpContext = new DefaultHttpContext();
        if (body is not null)
            httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (signatureHeader is not null)
            httpContext.Request.Headers["Paymongo-Signature"] = signatureHeader;

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        return controller;
    }

    private static string PaymentPaidPayload(Guid invoiceId) =>
        $$"""
        {
          "data": {
            "attributes": {
              "type": "payment.paid",
              "data": {
                "id": "pay_test123",
                "attributes": {
                  "amount": 1500000,
                  "currency": "PHP",
                  "metadata": { "invoice_id": "{{invoiceId}}" }
                }
              }
            }
          }
        }
        """;

    private static string SignPayload(string body, long timestamp, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        return $"t={timestamp},te={Convert.ToHexStringLower(hash)}";
    }

    private sealed class NoopEmailService : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoopErrorLoggingService : IErrorLoggingService
    {
        public Task LogAsync(
            Guid? tenantId, string errorType, string source, string message,
            string? stackTrace, int? httpStatus, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class NoopBackgroundJobLogService : IBackgroundJobLogService
    {
        public Task<Guid> StartAsync(string jobType, CancellationToken cancellationToken = default)
            => Task.FromResult(Guid.NewGuid());
        public Task CompleteAsync(Guid logId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task FailAsync(Guid logId, string errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoopPdfService : IPdfService
    {
        public Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(Array.Empty<byte>());
    }

    private sealed class NoopAutoJournalService : IAutoJournalService
    {
        public Task GenerateInvoiceJournalAsync(Guid invoiceId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
        public Task GeneratePaymentJournalAsync(Guid paymentId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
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

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Status updates to Viewed when client opens the link
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_OpeningPayLink_UpdatesStatusToViewed()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice has status "Sent"
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent");

        try
        {
            var controller = BuildInvoicesController(tenantId, "Acme Corp");

            // When: the client opens /pay/{invoiceId}, which pings the viewed endpoint
            var result = await controller.MarkViewed(invoiceId);

            // Then: the status updates to "Viewed" ...
            Assert.IsType<NoContentResult>(result);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            var viewedAt = await conn.ExecuteScalarAsync<DateTime?>(
                "SELECT viewed_at FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("viewed", status);
            Assert.NotNull(viewedAt);

            // ... and an audit trail row exists so the sender's realtime feed has
            // something to react to (the UI subscribes to invoices UPDATE directly).
            var history = await conn.QuerySingleAsync(
                "SELECT old_status, new_status FROM invoice_status_history WHERE invoice_id = @Id",
                new { Id = invoiceId });
            Assert.Equal("sent", (string)history.old_status);
            Assert.Equal("viewed", (string)history.new_status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_ViewingADraftInvoice_IsIgnored()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice that is still a draft (never sent)
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "draft");

        try
        {
            var controller = BuildInvoicesController(tenantId, "Acme Corp");

            // When: /pay/{invoiceId} is opened anyway (e.g. a stale/guessed link)
            var result = await controller.MarkViewed(invoiceId);

            // Then: the transition is rejected — only "sent" invoices can become "viewed"
            Assert.IsType<NoContentResult>(result);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("draft", status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Status updates to Overdue automatically
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_SentInvoicePastDueDate_BecomesOverdueWhenSweepRuns()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice is "Sent" and the due date was yesterday
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent", DateTimeOffset.UtcNow.AddDays(-1));

        try
        {
            var sweep = new OverdueInvoiceService(BuildDapperContext(), new NoopErrorLoggingService(), new NoopBackgroundJobLogService(), NullLogger<OverdueInvoiceService>.Instance);

            // When: the background job runs
            await sweep.ProcessOverdueInvoicesAsync(CancellationToken.None);

            // Then: the status updates to "Overdue" ...
            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("overdue", status);

            // ... with an audit row the dashboard's overdue-alerts query can rely on
            var history = await conn.QuerySingleAsync(
                "SELECT old_status, new_status FROM invoice_status_history WHERE invoice_id = @Id",
                new { Id = invoiceId });
            Assert.Equal("sent", (string)history.old_status);
            Assert.Equal("overdue", (string)history.new_status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_ViewedInvoicePastDueDate_AlsoBecomesOverdue()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "viewed", DateTimeOffset.UtcNow.AddDays(-3));

        try
        {
            var sweep = new OverdueInvoiceService(BuildDapperContext(), new NoopErrorLoggingService(), new NoopBackgroundJobLogService(), NullLogger<OverdueInvoiceService>.Instance);
            await sweep.ProcessOverdueInvoicesAsync(CancellationToken.None);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("overdue", status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_SentInvoiceNotYetDue_IsUntouchedBySweep()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice is "Sent" but its due date is in the future
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent", DateTimeOffset.UtcNow.AddDays(14));

        try
        {
            var sweep = new OverdueInvoiceService(BuildDapperContext(), new NoopErrorLoggingService(), new NoopBackgroundJobLogService(), NullLogger<OverdueInvoiceService>.Instance);
            await sweep.ProcessOverdueInvoicesAsync(CancellationToken.None);

            // Then: the sweep leaves it alone
            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("sent", status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Status updates to Paid on payment confirmation
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_ConfirmedPaymentWebhook_UpdatesStatusToPaidWithTimestamp()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice has status "Sent"
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent");

        try
        {
            var body = PaymentPaidPayload(invoiceId);
            var signature = SignPayload(body, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), WebhookSecret);
            var controller = BuildWebhookController(body, signature);

            // When: a confirmed PayMongo payment webhook is received
            var result = await controller.Receive(CancellationToken.None);

            // Then: status updates to "Paid" with a paid_at timestamp
            Assert.IsType<OkResult>(result);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            var paidAt = await conn.ExecuteScalarAsync<DateTime?>(
                "SELECT paid_at FROM invoices WHERE id = @Id", new { Id = invoiceId });
            var outstanding = await conn.ExecuteScalarAsync<decimal>(
                "SELECT outstanding_balance FROM invoices WHERE id = @Id", new { Id = invoiceId });

            Assert.Equal("paid", status);
            Assert.NotNull(paidAt);
            Assert.Equal(0m, outstanding);

            var history = await conn.QuerySingleAsync(
                "SELECT old_status, new_status FROM invoice_status_history WHERE invoice_id = @Id",
                new { Id = invoiceId });
            Assert.Equal("sent", (string)history.old_status);
            Assert.Equal("paid", (string)history.new_status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_WebhookWithInvalidSignature_IsRejectedAndInvoiceUnchanged()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent");

        try
        {
            var body = PaymentPaidPayload(invoiceId);
            // Signed with the wrong secret — simulates a forged/tampered webhook
            var forgedSignature = SignPayload(body, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "not-the-real-secret");
            var controller = BuildWebhookController(body, forgedSignature);

            var result = await controller.Receive(CancellationToken.None);

            Assert.IsType<UnauthorizedResult>(result);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("sent", status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_DuplicateWebhookDelivery_IsIdempotent()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: an invoice already marked "Paid" by an earlier delivery of the same event
        var (tenantId, invoiceId) = await SeedInvoiceAsync(conn, "sent");

        try
        {
            var body = PaymentPaidPayload(invoiceId);
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var signature = SignPayload(body, timestamp, WebhookSecret);

            await BuildWebhookController(body, signature).Receive(CancellationToken.None);

            // When: PayMongo retries and redelivers the exact same event
            var secondResult = await BuildWebhookController(body, signature).Receive(CancellationToken.None);

            // Then: the second delivery is acknowledged but makes no further changes
            Assert.IsType<OkResult>(secondResult);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("paid", status);

            var historyCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM invoice_status_history WHERE invoice_id = @Id", new { Id = invoiceId });
            Assert.Equal(1, historyCount);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }
}
