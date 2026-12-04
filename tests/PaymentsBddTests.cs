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
/// CRVA-77 PayMongo Payment Acceptance, CRVA-79 Webhook Reconciliation, CRVA-80 Manual Payment Recording.
/// Scenarios that need a database are skipped unless TEST_DATABASE_URL is set (same as the other *BddTests).
/// </summary>
public class PaymentsBddTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("TEST_DATABASE_URL");
    private const string WebhookSecret = "whsec_payments_test";

    // ── Fakes & helpers ───────────────────────────────────────────────────────

    private sealed class StubTenantContext(Guid tenantId) : ITenantContext
    {
        public Tenant? Tenant => new() { Id = tenantId, Name = "Acme", Slug = "t" };
        public Guid? TenantId => tenantId;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    private sealed class NoopAudit : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize, Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    private sealed class FakePayMongo : IPayMongoService
    {
        public Func<string> InvoiceIdOnIntent { get; set; } = () => "";
        public bool FailAttach { get; set; }
        public long? LastAmount { get; private set; }
        public Dictionary<string, string>? LastMetadata { get; private set; }

        public Task<PaymentIntentDto> CreatePaymentIntentAsync(long amount, string currency, string description,
            Dictionary<string, string> metadata, CancellationToken cancellationToken = default)
        {
            LastAmount = amount; LastMetadata = metadata;
            return Task.FromResult(new PaymentIntentDto("pi_1", "pi_1_client", "awaiting_payment_method", amount, currency, null, metadata["invoiceId"]));
        }

        public Task<AttachedIntentDto> AttachPaymentMethodAsync(string intentId, string methodId, string clientKey, string returnUrl,
            CancellationToken cancellationToken = default) =>
            FailAttach
                ? throw new PayMongoException("declined", 402)
                : Task.FromResult(new AttachedIntentDto(intentId, "awaiting_next_action", "https://gcash.test/redirect"));

        public Task<PaymentIntentDto> RetrievePaymentIntentAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PaymentIntentDto(id, "ck", "awaiting_payment_method", 0, "PHP", null, InvoiceIdOnIntent()));
    }

    private static DapperContext Dapper() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString ?? "Host=localhost;Database=unused" })
            .Build());

    private static IPaymentRecorder Recorder() => new PaymentRecorder(new AutoJournalService(new LedgerService(Dapper())));

    private static PayMongoWebhookController Webhook(string body, string? signature)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PAYMONGO_WEBHOOK_SECRET"] = WebhookSecret })
            .Build();
        var controller = new PayMongoWebhookController(config, Dapper(), Recorder(), NullLogger<PayMongoWebhookController>.Instance);
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (signature is not null) http.Request.Headers["Paymongo-Signature"] = signature;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static string Sign(string body, string secret)
    {
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return $"t={ts},te={Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{ts}.{body}")))}";
    }

    private static string PaidEvent(Guid invoiceId, string paymentId = "pay_abc", long centavos = 500_000) =>
        $$"""
        { "data": { "attributes": { "type": "payment.paid", "data": { "id": "{{paymentId}}", "attributes": {
            "amount": {{centavos}}, "currency": "PHP", "source": { "type": "gcash" },
            "metadata": { "invoiceId": "{{invoiceId}}" } } } } } }
        """;

    private static PaymentsController Payments(Guid tenantId, Guid userId)
    {
        var c = new PaymentsController(
            new PaymentRepository(Dapper(), new StubTenantContext(tenantId)),
            new NoopAudit(), new StubTenantContext(tenantId),
            new AutoJournalService(new LedgerService(Dapper())), Recorder(), Dapper());
        c.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId.ToString())], "Test")),
            },
        };
        return c;
    }

    private static async Task<(Guid tenantId, Guid invoiceId)> SeedAsync(
        NpgsqlConnection conn, decimal amount, string status = "sent", string currency = "PHP")
    {
        var tenantId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        await conn.ExecuteAsync(
            "INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@t, 'Acme', @s, now(), now())",
            new { t = tenantId, s = $"pay-{tenantId:N}" });
        await new ChartOfAccountsSeeder(Dapper()).SeedAsync(tenantId);
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount, discount_amount,
                                  fx_rate, status, issued_date, outstanding_balance, currency, is_deleted, created_at, updated_at)
            VALUES (@i, @t, 'INV-2026-0001', @a, @a, 0, 0, 0, 1, @st, now(), @a, @cur, false, now(), now())
            """,
            new { i = invoiceId, t = tenantId, a = amount, st = status, cur = currency });
        return (tenantId, invoiceId);
    }

    private static Task CleanupAsync(NpgsqlConnection conn, Guid tenantId) =>
        conn.ExecuteAsync(
            """
            DELETE FROM journal_entry_lines WHERE tenant_id = @t;
            DELETE FROM journal_entries     WHERE tenant_id = @t;
            DELETE FROM payments            WHERE tenant_id = @t;
            DELETE FROM invoice_status_history WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @t);
            DELETE FROM invoices            WHERE tenant_id = @t;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @t;
            DELETE FROM tenants             WHERE id        = @t;
            """, new { t = tenantId });

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-79 — Webhook reconciliation
    // ═════════════════════════════════════════════════════════════════════════

    [Fact] // Scenario: Invalid signature is rejected (no database needed)
    public async Task Webhook_InvalidSignature_Returns401_AndNoChanges()
    {
        var body = PaidEvent(Guid.NewGuid());
        var result = await Webhook(body, Sign(body, "wrong_secret")).Receive(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Webhook_MissingSignatureHeader_Returns401()
    {
        var result = await Webhook(PaidEvent(Guid.NewGuid()), null).Receive(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [SkippableFact] // Scenario: Payment webhook marks invoice Paid
    public async Task Webhook_PaymentPaid_MarksPaid_CreatesPayment_PostsJournal()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var body = PaidEvent(invoiceId);
            var result = await Webhook(body, Sign(body, WebhookSecret)).Receive(CancellationToken.None);
            Assert.IsType<OkResult>(result);

            Assert.Equal("paid", await conn.ExecuteScalarAsync<string>("SELECT status FROM invoices WHERE id = @i", new { i = invoiceId }));

            var payment = await conn.QuerySingleAsync(
                "SELECT id, amount, payment_type, method, paymongo_payment_id FROM payments WHERE invoice_id = @i", new { i = invoiceId });
            Assert.Equal(5_000m, (decimal)payment.amount);
            Assert.Equal("online", (string)payment.payment_type);
            Assert.Equal("pay_abc", (string)payment.paymongo_payment_id);

            var lines = (await conn.QueryAsync<(string Code, long Dr, long Cr)>(
                """
                SELECT coa.account_code, jel.debit_amount, jel.credit_amount
                FROM journal_entries je
                JOIN journal_entry_lines jel ON jel.journal_entry_id = je.id
                JOIN chart_of_accounts coa ON coa.id = jel.account_id
                WHERE je.reference_id = @p
                """, new { p = (Guid)payment.id })).ToList();
            Assert.Equal(500_000L, lines.Single(l => l.Code == "1010").Dr); // DR Cash
            Assert.Equal(500_000L, lines.Single(l => l.Code == "1020").Cr); // CR AR
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Scenario: Duplicate webhook is handled idempotently
    public async Task Webhook_DuplicateDelivery_Returns200_NoDuplicateRecords()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var body = PaidEvent(invoiceId);
            var sig = Sign(body, WebhookSecret);
            await Webhook(body, sig).Receive(CancellationToken.None);
            var second = await Webhook(body, sig).Receive(CancellationToken.None);

            Assert.IsType<OkResult>(second);
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM payments WHERE invoice_id = @i", new { i = invoiceId }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM journal_entries WHERE tenant_id = @t AND reference_type = 'payment'", new { t = tenantId }));
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-80 — Manual payment recording
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact] // Scenario: User records a full cash payment
    public async Task Offline_FullCashPayment_MarksPaid_WithPaymentAndJournal()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var result = await Payments(tenantId, Guid.NewGuid()).RecordOffline(
                invoiceId, new RecordOfflinePaymentRequest(5_000m, "cash", DateTimeOffset.UtcNow));
            Assert.IsType<OkObjectResult>(result);

            Assert.Equal("paid", await conn.ExecuteScalarAsync<string>("SELECT status FROM invoices WHERE id = @i", new { i = invoiceId }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM payments WHERE invoice_id = @i AND payment_type = 'offline' AND method = 'cash'", new { i = invoiceId }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM journal_entries WHERE tenant_id = @t AND reference_type = 'payment'", new { t = tenantId }));
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Scenario: User records a partial payment
    public async Task Offline_PartialPayment_KeepsStatus_AndShowsOutstandingBalance()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 10_000m);
        try
        {
            await Payments(tenantId, Guid.NewGuid()).RecordOffline(
                invoiceId, new RecordOfflinePaymentRequest(5_000m, "cash", DateTimeOffset.UtcNow));

            var inv = await conn.QuerySingleAsync("SELECT status, amount_paid, outstanding_balance FROM invoices WHERE id = @i", new { i = invoiceId });
            Assert.Equal("sent", (string)inv.status);
            Assert.Equal(5_000m, (decimal)inv.amount_paid);
            Assert.Equal(5_000m, (decimal)inv.outstanding_balance);
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Scenario: Cheque payment stores reference number
    public async Task Offline_ChequePayment_StoresReferenceNumber()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            await Payments(tenantId, Guid.NewGuid()).RecordOffline(
                invoiceId, new RecordOfflinePaymentRequest(5_000m, "cheque", DateTimeOffset.UtcNow, "CHK-20260601"));

            Assert.Equal("CHK-20260601", await conn.ExecuteScalarAsync<string>(
                "SELECT reference_number FROM payments WHERE invoice_id = @i", new { i = invoiceId }));
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Validation: amount > 0 and <= outstanding balance
    public async Task Offline_AmountAboveOutstanding_IsRejected_AndNothingChanges()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 1_000m);
        try
        {
            var result = await Payments(tenantId, Guid.NewGuid()).RecordOffline(
                invoiceId, new RecordOfflinePaymentRequest(1_000.01m, "cash", DateTimeOffset.UtcNow));
            Assert.IsType<BadRequestObjectResult>(result);
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM payments WHERE invoice_id = @i", new { i = invoiceId }));
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [Fact] // Validation that needs no database: a cheque without a reference number
    public async Task Offline_ChequeWithoutReference_IsRejected()
    {
        var result = await Payments(Guid.NewGuid(), Guid.NewGuid()).RecordOffline(
            Guid.NewGuid(), new RecordOfflinePaymentRequest(100m, "cheque", DateTimeOffset.UtcNow));
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Offline_UnknownMethod_IsRejected()
    {
        var result = await Payments(Guid.NewGuid(), Guid.NewGuid()).RecordOffline(
            Guid.NewGuid(), new RecordOfflinePaymentRequest(100m, "bitcoin", DateTimeOffset.UtcNow));
        Assert.IsType<BadRequestObjectResult>(result);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-77 — PayMongo payment acceptance (backend contract)
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact] // Intent stamps invoice/tenant metadata, charges the outstanding balance in centavos, returns {clientKey,intentId}
    public async Task Pay_CreateIntent_UsesCentavosAndMetadata()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var fake = new FakePayMongo();
            var controller = new PayController(Dapper(), fake, NullLogger<PayController>.Instance);

            var result = await controller.CreateIntent(invoiceId, CancellationToken.None);

            Assert.IsType<OkObjectResult>(result);
            Assert.Equal(500_000L, fake.LastAmount);
            Assert.Equal(invoiceId.ToString(), fake.LastMetadata!["invoiceId"]);
            Assert.Equal(tenantId.ToString(), fake.LastMetadata["tenantId"]);
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Scenario: Failed payment — invoice status is unchanged
    public async Task Pay_FailedAttach_ReturnsError_AndInvoiceUnchanged()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var fake = new FakePayMongo { FailAttach = true, InvoiceIdOnIntent = () => invoiceId.ToString() };
            var controller = new PayController(Dapper(), fake, NullLogger<PayController>.Instance);

            var result = await controller.Attach(invoiceId, new PayController.AttachRequest("pi_1", "pm_1", "ck", "https://x"), CancellationToken.None);

            Assert.Equal(502, ((ObjectResult)result).StatusCode);
            Assert.Equal("sent", await conn.ExecuteScalarAsync<string>("SELECT status FROM invoices WHERE id = @i", new { i = invoiceId }));
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // An intent created for a different invoice can't be attached through this one
    public async Task Pay_Attach_RejectsIntentFromAnotherInvoice()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var fake = new FakePayMongo { InvoiceIdOnIntent = () => Guid.NewGuid().ToString() };
            var controller = new PayController(Dapper(), fake, NullLogger<PayController>.Instance);

            var result = await controller.Attach(invoiceId, new PayController.AttachRequest("pi_1", "pm_1", "ck", "https://x"), CancellationToken.None);
            Assert.IsType<BadRequestObjectResult>(result);
        }
        finally { await CleanupAsync(conn, tenantId); }
    }

    [SkippableFact] // Scenario: Payment page shows all supported methods (API advertises them)
    public async Task Pay_Summary_ListsAllSupportedMethods()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        var (tenantId, invoiceId) = await SeedAsync(conn, 5_000m);
        try
        {
            var controller = new PayController(Dapper(), new FakePayMongo(), NullLogger<PayController>.Instance);
            var ok = Assert.IsType<OkObjectResult>(await controller.GetSummary(invoiceId, CancellationToken.None));
            var methods = (string[])ok.Value!.GetType().GetProperty("supportedMethods")!.GetValue(ok.Value)!;
            Assert.Equal(["gcash", "maya", "card", "bank_transfer"], methods);
        }
        finally { await CleanupAsync(conn, tenantId); }
    }
}
