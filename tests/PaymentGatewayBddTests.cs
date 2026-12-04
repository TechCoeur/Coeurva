using System.Net;
using System.Security.Cryptography;
using System.Text;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Payments;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Any payment gateway, on the business's own account (builds on CRVA-77/79).
///   Scenario: HitPay checkout is created with the business's own API key
///   Scenario: A paid HitPay request is read from the gateway, not trusted from the webhook
///   Scenario: Webhook signatures are verified when the gateway signs them
///   Scenario: A paid gateway payment posts the books exactly once (DB; skipped without TEST_DATABASE_URL)
/// </summary>
public class PaymentGatewayBddTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("TEST_DATABASE_URL");
    private static readonly GatewayCredentials Creds = new("key_live_abc123", "whsalt", Sandbox: false);

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return respond(request, LastBody ?? "");
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class FakeStore(GatewayCredentials? creds) : IGatewayCredentialStore
    {
        public Task<GatewayConfig?> GetAsync(Guid tenantId, string provider, CancellationToken ct = default) =>
            Task.FromResult<GatewayConfig?>(creds is null ? null : new GatewayConfig(provider, true, creds.Sandbox, "c123", creds));
        public Task<IReadOnlyList<GatewayConfig>> ListAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<GatewayConfig>>([]);
        public Task SaveAsync(Guid t, string p, GatewayCredentials c, bool e, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(Guid t, string p, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeProvider(ProviderPaymentStatus status) : IPaymentProvider
    {
        public string Key => "fake";
        public string DisplayName => "Fake";
        public bool SupportsCurrency(string currency) => true;
        public Task<CheckoutResult> CreateCheckoutAsync(GatewayCredentials c, CheckoutRequest r, CancellationToken ct = default) =>
            Task.FromResult(new CheckoutResult("req_1", "https://checkout.test/req_1"));
        public Task<ProviderPaymentStatus> GetStatusAsync(GatewayCredentials c, string id, CancellationToken ct = default) =>
            Task.FromResult(status);
        public WebhookSignature VerifyWebhook(GatewayCredentials c, string body, IReadOnlyDictionary<string, string> h) => WebhookSignature.NotSigned;
        public IReadOnlyList<string> ExtractReferences(string body, string? contentType) => [];
    }

    private static HitPayProvider HitPay(StubHandler handler) => new(new HttpClient(handler));

    private static CheckoutRequest Checkout() => new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222"),
        "INV-2026-0001", 5000m, "PHP", "Juan Dela Cruz", "juan@example.com",
        "https://app.coeurva.ph/pay/x", "https://api.coeurva.ph/api/webhooks/hitpay/t");

    // ── HitPay: checkout ──────────────────────────────────────────────────────

    [Fact]
    public async Task HitPay_CreateCheckout_UsesBusinessKey_ProductionHost_AndReturnsHostedUrl()
    {
        var handler = new StubHandler((_, _) => Json("""{ "id": "req-123", "url": "https://securecheckout.hit-pay.com/payment-request/@acme/req-123/checkout", "status": "pending" }"""));

        var result = await HitPay(handler).CreateCheckoutAsync(Creds, Checkout());

        Assert.Equal("req-123", result.ProviderPaymentId);
        Assert.StartsWith("https://securecheckout.hit-pay.com/", result.CheckoutUrl);
        Assert.Equal("https://api.hit-pay.com/v1/payment-requests", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("key_live_abc123", handler.LastRequest.Headers.GetValues("X-BUSINESS-API-KEY").Single());
        Assert.Contains("\"amount\":\"5000.00\"", handler.LastBody);
        Assert.Contains("\"currency\":\"PHP\"", handler.LastBody);
        Assert.Contains("\"reference_number\":\"11111111-1111-1111-1111-111111111111\"", handler.LastBody);
        Assert.Contains("\"webhook\":\"https://api.coeurva.ph/api/webhooks/hitpay/t\"", handler.LastBody);
    }

    [Fact]
    public async Task HitPay_Sandbox_UsesSandboxHost()
    {
        var handler = new StubHandler((_, _) => Json("""{ "id": "r", "url": "https://x" }"""));
        await HitPay(handler).CreateCheckoutAsync(Creds with { Sandbox = true }, Checkout());
        Assert.StartsWith("https://api.sandbox.hit-pay.com/", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task HitPay_ApiError_SurfacesAsProviderException()
    {
        var handler = new StubHandler((_, _) => Json("""{ "message": "bad" }""", HttpStatusCode.UnprocessableEntity));
        var ex = await Assert.ThrowsAsync<PaymentProviderException>(() => HitPay(handler).CreateCheckoutAsync(Creds, Checkout()));
        Assert.Equal(422, ex.StatusCode);
    }

    [Fact]
    public void HitPay_OnlySupportsPhp()
    {
        var p = HitPay(new StubHandler((_, _) => Json("{}")));
        Assert.True(p.SupportsCurrency("PHP"));
        Assert.False(p.SupportsCurrency("USD"));
    }

    // ── HitPay: status is read from the gateway ───────────────────────────────

    [Fact]
    public async Task HitPay_GetStatus_SucceededPayment_IsPaid_WithAmountAndPaymentId()
    {
        var handler = new StubHandler((_, _) => Json("""
            { "id": "req-123", "status": "completed",
              "payments": [ { "id": "pay-9", "status": "succeeded", "amount": "5000.00" } ] }
            """));

        var status = await HitPay(handler).GetStatusAsync(Creds, "req-123");

        Assert.Equal(ProviderPaymentState.Paid, status.State);
        Assert.Equal(5000m, status.AmountPaid);
        Assert.Equal("pay-9", status.ProviderPaymentId);
        Assert.Equal("https://api.hit-pay.com/v1/payment-requests/req-123", handler.LastRequest!.RequestUri!.ToString());
    }

    [Theory]
    [InlineData("pending", ProviderPaymentState.Pending)]
    [InlineData("failed", ProviderPaymentState.Failed)]
    [InlineData("expired", ProviderPaymentState.Expired)]
    [InlineData("canceled", ProviderPaymentState.Cancelled)]
    public async Task HitPay_GetStatus_MapsRequestStatus_WhenNoSuccessfulPayment(string hitpayStatus, ProviderPaymentState expected)
    {
        var handler = new StubHandler((_, _) => Json($$"""{ "id": "r", "status": "{{hitpayStatus}}", "payments": [ { "id": "p", "status": "failed", "amount": "1.00" } ] }"""));
        Assert.Equal(expected, (await HitPay(handler).GetStatusAsync(Creds, "r")).State);
    }

    [Fact]
    public async Task HitPay_GetStatus_CompletedRequestWithoutSucceededPayment_IsNotPaid()
    {
        // A "completed" label alone must not book money; only a succeeded payments[] entry does.
        var handler = new StubHandler((_, _) => Json("""{ "id": "r", "status": "completed", "payments": [] }"""));
        Assert.NotEqual(ProviderPaymentState.Paid, (await HitPay(handler).GetStatusAsync(Creds, "r")).State);
    }

    // ── HitPay: webhook ───────────────────────────────────────────────────────

    private static string Hmac(string body, string salt)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(salt));
        return Convert.ToHexStringLower(h.ComputeHash(Encoding.UTF8.GetBytes(body)));
    }

    [Fact]
    public void HitPay_Webhook_ValidSignature_IsValid()
    {
        const string body = """{"id":"req-123"}""";
        var headers = new Dictionary<string, string> { ["Hitpay-Signature"] = Hmac(body, "whsalt") };
        Assert.Equal(WebhookSignature.Valid, HitPay(new StubHandler((_, _) => Json("{}"))).VerifyWebhook(Creds, body, headers));
    }

    [Fact]
    public void HitPay_Webhook_WrongSignature_IsInvalid()
    {
        const string body = """{"id":"req-123"}""";
        var headers = new Dictionary<string, string> { ["Hitpay-Signature"] = Hmac(body, "other-salt") };
        Assert.Equal(WebhookSignature.Invalid, HitPay(new StubHandler((_, _) => Json("{}"))).VerifyWebhook(Creds, body, headers));
    }

    [Fact]
    public void HitPay_Webhook_TamperedBody_IsInvalid()
    {
        var headers = new Dictionary<string, string> { ["Hitpay-Signature"] = Hmac("""{"id":"a"}""", "whsalt") };
        Assert.Equal(WebhookSignature.Invalid, HitPay(new StubHandler((_, _) => Json("{}"))).VerifyWebhook(Creds, """{"id":"b"}""", headers));
    }

    [Fact]
    public void HitPay_Webhook_WithoutSignatureHeader_IsNotSigned()
    {
        Assert.Equal(WebhookSignature.NotSigned,
            HitPay(new StubHandler((_, _) => Json("{}"))).VerifyWebhook(Creds, "{}", new Dictionary<string, string>()));
    }

    [Fact]
    public void HitPay_ExtractReferences_ReadsJsonAndFormBodies()
    {
        var p = HitPay(new StubHandler((_, _) => Json("{}")));
        Assert.Contains("req-123", p.ExtractReferences("""{"payment_request_id":"req-123","reference_number":"inv-1"}""", "application/json"));
        var form = p.ExtractReferences("payment_request_id=req-9&reference_number=inv-2&status=completed", "application/x-www-form-urlencoded");
        Assert.Contains("req-9", form);
        Assert.Contains("inv-2", form);
        Assert.Empty(p.ExtractReferences("garbage", null));
    }

    // ── Registry: any gateway can be plugged in ───────────────────────────────

    [Fact]
    public void Registry_ResolvesProvidersByKey_CaseInsensitive()
    {
        var registry = new PaymentProviderRegistry([HitPay(new StubHandler((_, _) => Json("{}"))), new FakeProvider(new ProviderPaymentStatus(ProviderPaymentState.Pending))]);
        Assert.Equal("hitpay", registry.Find("HITPAY")!.Key);
        Assert.Equal("fake", registry.Find("fake")!.Key);
        Assert.Null(registry.Find("nope"));
        Assert.Equal(2, registry.All.Count);
    }

    // ── DB: a paid gateway payment posts the books exactly once ───────────────

    private static DapperContext Dapper() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString ?? "Host=localhost;Database=unused" }).Build());

    [SkippableFact]
    public async Task Confirm_PaidAtGateway_RecordsPaymentAndJournal_ExactlyOnce()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        await conn.ExecuteAsync("INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@t, 'Acme', @s, now(), now())",
            new { t = tenantId, s = $"gw-{tenantId:N}" });
        await new ChartOfAccountsSeeder(Dapper()).SeedAsync(tenantId);
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount, discount_amount, fx_rate,
                                  status, issued_date, outstanding_balance, currency, is_deleted, created_at, updated_at)
            VALUES (@i, @t, 'INV-2026-0001', 5000, 5000, 0, 0, 0, 1, 'sent', now(), 5000, 'PHP', false, now(), now())
            """, new { i = invoiceId, t = tenantId });
        var attemptId = Guid.NewGuid();
        await conn.ExecuteAsync(
            "INSERT INTO payment_attempts (id, tenant_id, invoice_id, provider, provider_payment_id, status) VALUES (@a, @t, @i, 'fake', 'req_1', 'pending')",
            new { a = attemptId, t = tenantId, i = invoiceId });

        try
        {
            var service = new PaymentConfirmationService(
                Dapper(),
                new PaymentProviderRegistry([new FakeProvider(new ProviderPaymentStatus(ProviderPaymentState.Paid, 5000m, "pay_77"))]),
                new FakeStore(Creds),
                new PaymentRecorder(new AutoJournalService(new LedgerService(Dapper()))),
                NullLogger<PaymentConfirmationService>.Instance);

            var attempt = new PaymentAttempt(attemptId, tenantId, invoiceId, "fake", "req_1", "pending");
            Assert.Equal(ConfirmOutcome.Recorded, await service.ConfirmAsync(attempt));
            Assert.Equal(ConfirmOutcome.AlreadyRecorded, await service.ConfirmAsync(attempt)); // duplicate webhook / page poll

            Assert.Equal("paid", await conn.ExecuteScalarAsync<string>("SELECT status FROM invoices WHERE id = @i", new { i = invoiceId }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM payments WHERE invoice_id = @i AND provider = 'fake' AND provider_payment_id = 'pay_77'", new { i = invoiceId }));
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM journal_entries WHERE tenant_id = @t AND reference_type = 'payment'", new { t = tenantId }));
            Assert.Equal("paid", await conn.ExecuteScalarAsync<string>("SELECT status FROM payment_attempts WHERE id = @a", new { a = attemptId }));
        }
        finally
        {
            await conn.ExecuteAsync(
                """
                DELETE FROM journal_entry_lines WHERE tenant_id = @t;
                DELETE FROM journal_entries     WHERE tenant_id = @t;
                DELETE FROM payment_attempts    WHERE tenant_id = @t;
                DELETE FROM payments            WHERE tenant_id = @t;
                DELETE FROM invoice_status_history WHERE invoice_id = @i;
                DELETE FROM invoices            WHERE tenant_id = @t;
                DELETE FROM chart_of_accounts   WHERE tenant_id = @t;
                DELETE FROM tenants             WHERE id        = @t;
                """, new { t = tenantId, i = invoiceId });
        }
    }

    [Fact]
    public async Task Confirm_StillPending_RecordsNothing_NoDatabaseNeeded()
    {
        var service = new PaymentConfirmationService(
            Dapper(),
            new PaymentProviderRegistry([new FakeProvider(new ProviderPaymentStatus(ProviderPaymentState.Pending))]),
            new FakeStore(Creds),
            new PaymentRecorder(new AutoJournalService(new LedgerService(Dapper()))),
            NullLogger<PaymentConfirmationService>.Instance);

        var outcome = await service.ConfirmAsync(new PaymentAttempt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fake", "req_1", "pending"));
        Assert.Equal(ConfirmOutcome.StillPending, outcome);
    }

    [Fact]
    public async Task Confirm_WithoutCredentials_DoesNothing()
    {
        var service = new PaymentConfirmationService(
            Dapper(),
            new PaymentProviderRegistry([new FakeProvider(new ProviderPaymentStatus(ProviderPaymentState.Paid, 1m, "p"))]),
            new FakeStore(null),
            new PaymentRecorder(new AutoJournalService(new LedgerService(Dapper()))),
            NullLogger<PaymentConfirmationService>.Instance);

        var outcome = await service.ConfirmAsync(new PaymentAttempt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fake", "req_1", "pending"));
        Assert.Equal(ConfirmOutcome.NoCredentials, outcome);
    }
}
