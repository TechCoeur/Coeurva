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
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using QuestPDF.Infrastructure;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Foreign Currency Invoices
///
///   Scenario: User creates a USD invoice
///     Given I select "USD" on the New Invoice page
///     When line items and totals are entered
///     Then all amounts show in USD ($)
///     And a PHP equivalent is shown below the total at the current exchange rate
///
///   Scenario: PDF shows both currencies
///     Given I download a USD invoice PDF
///     Then amounts are in USD
///     And a line reads "PHP Equivalent: ₱[amount] at ₱[rate]/USD on [date]"
///
///   Scenario: Payment link accepts the invoice currency
///     Given a USD invoice has a payment link
///     When the client opens it
///     Then the amount displays in USD
///
/// The "User creates a USD invoice" and "Payment link" scenarios are exercised
/// on the frontend (NewInvoice.tsx / PayInvoicePage.tsx render currency-tagged
/// amounts from data these tests confirm the backend actually produces — see
/// frontend/src/test/ForeignCurrencyInvoiceBddTests.test.tsx for that half).
/// This file covers the backend contract: that creating a non-PHP invoice
/// stamps a live FX rate and PHP equivalent, that the PDF's PHP-equivalent
/// line is worded exactly as specified, and that the public payment-link
/// endpoint surfaces the invoice's own currency and FX fields.
/// </summary>
public class ForeignCurrencyInvoiceBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    static ForeignCurrencyInvoiceBddTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    // ── Fakes ─────────────────────────────────────────────────────────────────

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

    private sealed class NoopEmailService : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoopAutoJournalService : IAutoJournalService
    {
        public Task GenerateInvoiceJournalAsync(Guid invoiceId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
        public Task GeneratePaymentJournalAsync(Guid paymentId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
    }

    private sealed class StubTenantContext(Guid tenantId) : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = tenantId, Name = "Acme Corp", Slug = "test" };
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

    private static InvoicesController BuildController(Guid tenantId)
    {
        var controller = new InvoicesController(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId), new InvoiceNumberService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId),
            new NoopEmailService(),
            new NoopAutoJournalService(),
            new PdfService(
                new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId), new InvoiceNumberService()),
                BuildDapperContext(),
                new HttpClient(),
                BuildConfiguration(),
                NullLogger<PdfService>.Instance),
            new CurrencyService(BuildDapperContext()),
            BuildConfiguration(),
            BuildDapperContext());

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "Test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return controller;
    }

    /// <summary>Seeds a tenant, a client, and a USD→PHP exchange rate that outranks
    /// any existing rate as GetLatestRatesAsync's "latest" (by effective_date).</summary>
    private static async Task<(Guid tenantId, Guid clientId, Guid exchangeRateId)> SeedTenantAndClientAsync(
        NpgsqlConnection conn, decimal usdToPhpRate)
    {
        var tenantId = Guid.NewGuid();
        var clientId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, contact_email, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, 'billing@acmecorp.ph', now(), now())
            """,
            new { TenantId = tenantId, Slug = $"fx-test-{tenantId:N}" });

        await conn.ExecuteAsync(
            """
            INSERT INTO contacts (id, tenant_id, first_name, last_name, email, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, 'Jane', 'Dela Cruz', 'jane@clientco.ph', false, now(), now())
            """,
            new { Id = clientId, TenantId = tenantId });

        var usdId = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT id FROM currencies WHERE code = 'USD'");
        if (usdId is null)
        {
            usdId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO currencies (id, code, name, symbol, created_at, updated_at)
                VALUES (@Id, 'USD', 'US Dollar', '$', now(), now())
                """,
                new { Id = usdId });
        }

        var phpId = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT id FROM currencies WHERE code = 'PHP'");
        if (phpId is null)
        {
            phpId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO currencies (id, code, name, symbol, created_at, updated_at)
                VALUES (@Id, 'PHP', 'Philippine Peso', '₱', now(), now())
                """,
                new { Id = phpId });
        }

        // This runs against the same (shared) database real traffic uses, which may
        // already have a live USD→PHP rate effective today — inserting at CURRENT_DATE
        // would either collide with it (unique index on from/to/effective_date) or,
        // worse, silently overwrite real rate data other invoices rely on. Seeding a
        // far-future date instead guarantees our row wins GetLatestRatesAsync's
        // MAX(effective_date) pick without ever touching an existing row, and it's
        // deleted by id in CleanupAsync afterward.
        var exchangeRateId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO exchange_rates (id, from_currency_id, to_currency_id, rate, effective_date, created_at, updated_at)
            VALUES (@Id, @UsdId, @PhpId, @Rate, (CURRENT_DATE + INTERVAL '1000 years')::date, now(), now())
            """,
            new { Id = exchangeRateId, UsdId = usdId, PhpId = phpId, Rate = usdToPhpRate });

        return (tenantId, clientId, exchangeRateId);
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId, Guid? exchangeRateId = null)
    {
        if (exchangeRateId is { } rateId)
            await conn.ExecuteAsync("DELETE FROM exchange_rates WHERE id = @Id", new { Id = rateId });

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

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: User creates a USD invoice
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_CreatingUsdInvoice_StampsLiveFxRateAndPhpEquivalent()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: a live USD→PHP rate of 58.50 is on file
        var (tenantId, clientId, exchangeRateId) = await SeedTenantAndClientAsync(conn, 58.50m);

        try
        {
            var controller = BuildController(tenantId);

            // When: a USD invoice is created with line items totaling $1,000
            var request = new CreateInvoiceRequest(
                clientId, "USD", 0m, 0m, null, null,
                [new CreateInvoiceLineRequest("Consulting", 1, 1000m)]);

            var result = await controller.Create(request);

            // Then: the response carries the live rate and the PHP equivalent at that rate
            var created = Assert.IsType<InvoiceResponse>(Assert.IsType<CreatedAtActionResult>(result).Value);
            Assert.Equal("USD", created.Currency);
            Assert.Equal(1000m, created.Amount);
            Assert.Equal(58.50m, created.FxRateUsed);
            Assert.Equal("live", created.FxRateSource);
            Assert.Equal(58_500_00L, created.PhpEquivalentTotal); // 1000 * 58.50, in centavos
        }
        finally
        {
            await CleanupAsync(conn, tenantId, exchangeRateId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_CreatingPhpInvoice_LeavesFxFieldsNull()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, clientId, exchangeRateId) = await SeedTenantAndClientAsync(conn, 58.50m);

        try
        {
            var controller = BuildController(tenantId);

            // Given/When: a PHP invoice (the default currency) is created
            var request = new CreateInvoiceRequest(
                clientId, "PHP", 0m, 0m, null, null,
                [new CreateInvoiceLineRequest("Consulting", 1, 1000m)]);

            var result = await controller.Create(request);

            // Then: there is no foreign currency to convert, so the FX fields stay unset
            var created = Assert.IsType<InvoiceResponse>(Assert.IsType<CreatedAtActionResult>(result).Value);
            Assert.Null(created.FxRateUsed);
            Assert.Null(created.FxRateSource);
            Assert.Null(created.PhpEquivalentTotal);
        }
        finally
        {
            await CleanupAsync(conn, tenantId, exchangeRateId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: PDF shows both currencies
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public void Scenario2_FormatPhpEquivalentLine_MatchesSpecifiedWording()
    {
        // Given/Then: the PHP-equivalent line reads exactly
        // "PHP Equivalent: ₱[amount] at ₱[rate]/USD on [date]"
        var issuedDate = new DateTimeOffset(2026, 7, 24, 0, 0, 0, TimeSpan.Zero);

        var line = PdfService.FormatPhpEquivalentLine(58_500.00m, 58.50m, "USD", issuedDate);

        Assert.Equal("PHP Equivalent: ₱58,500.00 at ₱58.5000/USD on Jul 24, 2026", line);
    }

    [Fact]
    public void ManualOverride_FormatPhpEquivalentLine_LabelsCustomRate()
    {
        // Given: an invoice used a custom rate
        var issuedDate = new DateTimeOffset(2026, 7, 24, 0, 0, 0, TimeSpan.Zero);

        // Then: the PDF line shows "₱58.50/USD (Custom Rate)"
        var line = PdfService.FormatPhpEquivalentLine(58_500.00m, 58.50m, "USD", issuedDate, "manual");

        Assert.Contains("₱58.50/USD (Custom Rate)", line);
        Assert.DoesNotContain("Jul 24, 2026", line);
    }

    [SkippableFact]
    public async Task Scenario2_DownloadPdf_ForUsdInvoiceGeneratesSuccessfully()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, clientId, exchangeRateId) = await SeedTenantAndClientAsync(conn, 58.50m);

        try
        {
            var controller = BuildController(tenantId);

            // Given: I download a USD invoice PDF
            var request = new CreateInvoiceRequest(
                clientId, "USD", 0m, 0m, null, null,
                [new CreateInvoiceLineRequest("Consulting", 1, 1000m)]);
            var created = Assert.IsType<InvoiceResponse>(Assert.IsType<CreatedAtActionResult>(await controller.Create(request)).Value);

            var pdfResult = await controller.DownloadPdf(created.Id);

            // Then: amounts are in USD and a well-formed PDF (containing the PHP
            // equivalent line, per Scenario2_FormatPhpEquivalentLine_*) comes back —
            // the raw PDF stream isn't plain-text-searchable (QuestPDF encodes
            // glyphs, not literal characters), so the exact wording is verified
            // directly against FormatPhpEquivalentLine above instead.
            var file = Assert.IsType<FileContentResult>(pdfResult);
            Assert.Equal("application/pdf", file.ContentType);
            Assert.True(file.FileContents.Length > 1_000);
        }
        finally
        {
            await CleanupAsync(conn, tenantId, exchangeRateId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Payment link accepts the invoice currency
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_PublicEndpoint_ReturnsInvoiceInItsOwnCurrency()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var (tenantId, clientId, exchangeRateId) = await SeedTenantAndClientAsync(conn, 58.50m);

        try
        {
            var controller = BuildController(tenantId);

            // Given: a USD invoice has a payment link
            var request = new CreateInvoiceRequest(
                clientId, "USD", 0m, 0m, null, null,
                [new CreateInvoiceLineRequest("Consulting", 1, 1000m)]);
            var created = Assert.IsType<InvoiceResponse>(Assert.IsType<CreatedAtActionResult>(await controller.Create(request)).Value);

            // When: the client opens it (the anonymous /invoices/{id}/public endpoint
            // backing PayInvoicePage.tsx)
            var publicResult = await controller.GetPublic(created.Id);

            // Then: the amount and currency displayed are the invoice's own — USD,
            // not converted to PHP — plus the FX context needed to show the equivalent
            var publicInvoice = Assert.IsType<PublicInvoiceResponse>(Assert.IsType<OkObjectResult>(publicResult).Value);
            Assert.Equal("USD", publicInvoice.Currency);
            Assert.Equal(1000m, publicInvoice.Amount);
            Assert.Equal(58.50m, publicInvoice.FxRateUsed);
            Assert.Equal(58_500_00L, publicInvoice.PhpEquivalentTotal);
        }
        finally
        {
            await CleanupAsync(conn, tenantId, exchangeRateId);
        }
    }
}
