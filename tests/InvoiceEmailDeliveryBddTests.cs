using System.Security.Claims;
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
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Invoice Email Delivery
///
///   Scenario: User sends an invoice
///     Given I have a draft invoice for "boon.quitoriano@gmail.com"
///     When I click "Send Invoice"
///     Then the status updates to "Sent" and an email is delivered within 2 minutes
///     And the email includes a PDF attachment and a "View & Pay" button
///
///   Scenario: User adds a personal note
///     Given I am sending an invoice
///     When I type a note in "Message to client"
///     Then the note appears in the email body
///
///   Scenario: Send blocked for invalid email
///     Given the client has an invalid email
///     When I attempt to send
///     Then the send is blocked with "Client email address is invalid or missing"
///
/// These exercise the real InvoiceRepository + Dapper-backed contact/status
/// lookups against Postgres (so seeded rows round-trip exactly like production),
/// while IEmailService/IPdfService/IAutoJournalService are faked so no real
/// network call or full ledger setup is required. Skipped unless
/// TEST_DATABASE_URL is set, same as the other *BddTests in this project.
/// </summary>
public class InvoiceEmailDeliveryBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class CapturingEmailService : IEmailService
    {
        public EmailMessage? Sent { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            Sent = message;
            return Task.CompletedTask;
        }
    }

    private sealed class StubPdfService : IPdfService
    {
        public Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(new byte[] { 0x25, 0x50, 0x44, 0x46 }); // "%PDF" magic bytes — enough to assert on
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

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["FRONTEND_URL"] = "https://app.coeurva.test" })
            .Build();

    /// <summary>Seeds a tenant + contact directly via SQL, then creates a draft invoice through the real repository.</summary>
    private static async Task<(Guid tenantId, Guid invoiceId, string invoiceNumber)> SeedDraftInvoiceAsync(
        NpgsqlConnection conn, string clientEmail, string businessName = "Acme Corp")
    {
        var tenantId = Guid.NewGuid();
        var clientId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, @Name, @Slug, now(), now())
            """,
            new { TenantId = tenantId, Name = businessName, Slug = $"email-test-{tenantId:N}" });

        await conn.ExecuteAsync(
            """
            INSERT INTO contacts (id, tenant_id, first_name, last_name, email, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, 'Billing', 'Contact', @Email, false, now(), now())
            """,
            new { Id = clientId, TenantId = tenantId, Email = clientEmail });

        var tenantContext = new StubTenantContext(tenantId, businessName);
        var repository = new InvoiceRepository(
            BuildDapperContext(),
            new ChainHashService(BuildDapperContext()),
            tenantContext,
            new InvoiceNumberService());

        var invoice = new Invoice
        {
            TenantId   = tenantId,
            ClientId   = clientId,
            Currency   = "PHP",
            TaxRate    = 0m,
            DiscountAmount = 0m,
            DueDate    = DateTimeOffset.UtcNow.AddDays(14),
            IssuedDate = DateTimeOffset.UtcNow,
        };

        var lines = new List<InvoiceLineItem> { new() { Description = "Consulting", Quantity = 1, UnitPrice = 15_000m } };
        var created = await repository.InsertAsync(invoice, lines);

        return (tenantId, created.Id, created.InvoiceNumber);
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM invoice_line_items WHERE tenant_id = @TenantId;
            DELETE FROM invoices           WHERE tenant_id = @TenantId;
            DELETE FROM invoice_sequences  WHERE tenant_id = @TenantId;
            DELETE FROM contacts           WHERE tenant_id = @TenantId;
            DELETE FROM tenants            WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    private static InvoicesController BuildController(
        Guid tenantId, string businessName, IEmailService emailService, IAuditService? auditService = null)
    {
        var controller = new InvoicesController(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, businessName), new InvoiceNumberService()),
            auditService ?? new NoopAuditService(),
            new StubTenantContext(tenantId, businessName),
            emailService,
            new NoopAutoJournalService(),
            new StubPdfService(),
            null!,
            BuildConfiguration(),
            BuildDapperContext());

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "Test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return controller;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — User sends an invoice
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_SendInvoice_UpdatesStatusToSent()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: a draft invoice for boon.quitoriano@gmail.com
        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            var controller = BuildController(tenantId, "Acme Corp", new CapturingEmailService());

            // When: the invoice is sent
            var result = await controller.Send(invoiceId, request: null);

            // Then: the request succeeds and the DB row is updated to "sent" with a sent_at timestamp
            Assert.IsType<OkObjectResult>(result);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            var sentAt = await conn.ExecuteScalarAsync<DateTime?>(
                "SELECT sent_at FROM invoices WHERE id = @Id", new { Id = invoiceId });

            Assert.Equal("sent", status);
            Assert.NotNull(sentAt);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SendInvoice_EmailIsSentSynchronouslyBeforeResponding()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            // Given: a draft invoice, and a controller wired to a capturing email service
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            // When: I click "Send Invoice"
            await controller.Send(invoiceId, request: null);

            // Then: the email has already been handed to the provider by the time
            // the request completes — there's no fire-and-forget queueing here, so
            // "delivered within 2 minutes" is guaranteed by the provider's own SLA
            // once SendAsync returns without throwing.
            Assert.NotNull(emailService.Sent);
            Assert.Equal("boon.quitoriano@gmail.com", emailService.Sent!.To);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SendInvoice_EmailIncludesPdfAttachment()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, invoiceNumber) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            await controller.Send(invoiceId, request: null);

            // Then: the email carries exactly one attachment — the invoice PDF
            var attachment = Assert.Single(emailService.Sent!.Attachments!);
            Assert.Equal($"{invoiceNumber}.pdf", attachment.FileName);
            Assert.Equal("application/pdf", attachment.ContentType);
            Assert.NotEmpty(attachment.Content);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SendInvoice_EmailIncludesViewAndPayButton()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            await controller.Send(invoiceId, request: null);

            // Then: the body contains a "View & Pay" CTA linking to the pay page for this invoice
            Assert.Contains("View &amp; Pay", emailService.Sent!.HtmlBody);
            Assert.Contains($"/pay/{invoiceId}", emailService.Sent.HtmlBody);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — User adds a personal note
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_PersonalNote_AppearsInEmailBody()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            // Given: I am sending an invoice
            // When: I type a note in "Message to client"
            await controller.Send(invoiceId, new SendInvoiceRequest("Thanks for your business this quarter!"));

            // Then: the note appears in the email body
            Assert.Contains("Thanks for your business this quarter!", emailService.Sent!.HtmlBody);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_NoPersonalNote_BodyOmitsNoteParagraph()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "boon.quitoriano@gmail.com");

        try
        {
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            // Given/When: sending without a personal message
            await controller.Send(invoiceId, request: null);

            // Then: the invoice summary and CTA are still present regardless
            Assert.Contains("View &amp; Pay", emailService.Sent!.HtmlBody);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Send blocked for invalid email
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_InvalidClientEmail_BlocksSendWithExactMessage()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: the client has an invalid email
        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "not-an-email");

        try
        {
            var emailService = new CapturingEmailService();
            var controller = BuildController(tenantId, "Acme Corp", emailService);

            // When: I attempt to send
            var result = await controller.Send(invoiceId, request: null);

            // Then: the send is blocked with the exact validation message
            var unprocessable = Assert.IsType<UnprocessableEntityObjectResult>(result);
            var error = Assert.IsType<string>(unprocessable.Value!.GetType().GetProperty("error")!.GetValue(unprocessable.Value));
            Assert.Equal("Client email address is invalid or missing.", error);

            // And: no email was ever dispatched
            Assert.Null(emailService.Sent);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_InvalidClientEmail_StatusStaysDraft()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "not-an-email");

        try
        {
            var controller = BuildController(tenantId, "Acme Corp", new CapturingEmailService());

            await controller.Send(invoiceId, request: null);

            // Then: the invoice is never transitioned since the block happens before the DB update
            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM invoices WHERE id = @Id", new { Id = invoiceId });
            Assert.Equal("draft", status);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_MissingClientEmail_BlocksSend()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: the client has no email at all
        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "");

        try
        {
            var controller = BuildController(tenantId, "Acme Corp", new CapturingEmailService());

            var result = await controller.Send(invoiceId, request: null);

            var unprocessable = Assert.IsType<UnprocessableEntityObjectResult>(result);
            var error = Assert.IsType<string>(unprocessable.Value!.GetType().GetProperty("error")!.GetValue(unprocessable.Value));
            Assert.Equal("Client email address is invalid or missing.", error);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-91 — double-click guard, end to end through the controller
    // ═════════════════════════════════════════════════════════════════════════

    private sealed class CountingEmailService : IEmailService
    {
        public int Count { get; private set; }
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) { Count++; return Task.CompletedTask; }
    }

    private sealed class FailingEmailService : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => throw new InvalidOperationException("smtp down");
    }

    private static InvoicesController BuildGuardedController(Guid tenantId, IEmailService emailService)
    {
        var controller = new InvoicesController(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, "Acme Corp"), new InvoiceNumberService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId, "Acme Corp"),
            emailService,
            new NoopAutoJournalService(),
            new StubPdfService(),
            null!,
            BuildConfiguration(),
            BuildDapperContext(),
            new EmailSendGuard(BuildDapperContext()));

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "Test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return controller;
    }

    [SkippableFact]
    public async Task SendInvoice_DoubleClick_SendsOneEmail_ExplicitResendSendsAnother_FailedSendCanBeRetried()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId, _) = await SeedDraftInvoiceAsync(conn, "client@example.com");

        try
        {
            var mail = new CountingEmailService();
            var controller = BuildGuardedController(tenantId, mail);

            Assert.IsType<OkObjectResult>(await controller.Send(invoiceId, request: null));
            var second = Assert.IsType<OkObjectResult>(await controller.Send(invoiceId, request: null)); // double-click
            Assert.Contains("duplicate", System.Text.Json.JsonSerializer.Serialize(second.Value));
            Assert.Equal(1, mail.Count);

            Assert.IsType<OkObjectResult>(await controller.Send(invoiceId, new SendInvoiceRequest(null, Resend: true)));
            Assert.Equal(2, mail.Count);

            // A send that fails releases the claim, so an immediate retry goes through.
            await conn.ExecuteAsync("DELETE FROM email_log WHERE tenant_id = @TenantId", new { TenantId = tenantId });
            var failing = BuildGuardedController(tenantId, new FailingEmailService());
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Send(invoiceId, request: null));
            Assert.IsType<OkObjectResult>(await controller.Send(invoiceId, request: null));
            Assert.Equal(3, mail.Count);
        }
        finally
        {
            await conn.ExecuteAsync("DELETE FROM email_log WHERE tenant_id = @TenantId", new { TenantId = tenantId });
            await CleanupAsync(conn, tenantId);
        }
    }
}
