using Coeurva.Api.Controllers;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// CRVA-85 / CRVA-86 acceptance criteria against a real database (skipped without TEST_DATABASE_URL):
///   USD invoice $1,000 at ₱56 → payment at ₱58 → DR Cash ₱58,000 | CR AR ₱56,000 | CR FX Gain ₱2,000 (one entry);
///   a USD invoice at ₱58 with today's rate ₱56 → unrealized loss ₱2,000 in AR aging;
///   the P&amp;L shows the FX gain and the USD revenue with its PHP equivalent and rate.
/// </summary>
public class FxEndToEndBddTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    private sealed class FixedRates(decimal usd) : ICurrencyService
    {
        public long ToPhpCentavos(decimal amount, string? currency = null) => 0;
        public long ConvertToPhp(long amount, string currency, Dictionary<string, decimal> rates) => 0;
        public string FormatAmount(long centavos, string currency) => "";
        public Task<Dictionary<string, decimal>> GetLatestRatesAsync() =>
            Task.FromResult(new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["PHP"] = 1m, ["USD"] = usd });
        public Task<DateTime?> GetRateLastUpdatedAsync() => Task.FromResult<DateTime?>(null);
    }

    private sealed class NoopEmail : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubTenant(Guid id) : ITenantContext
    {
        public Tenant? Tenant => new() { Id = id, Name = "FX E2E", Slug = "fx-e2e" };
        public Guid? TenantId => id;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? i) { }
    }

    private static DapperContext Dapper() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString }).Build());

    private static async Task SeedAsync(NpgsqlConnection conn, Guid tid)
    {
        await conn.ExecuteAsync(
            "INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@tid, 'FX E2E', @slug, now(), now())",
            new { tid, slug = $"fx-e2e-{tid:N}" });

        foreach (var (code, name, type) in new[]
        {
            ("1010", "Cash", "asset"), ("1020", "Accounts Receivable", "asset"), ("2020", "VAT Payable", "liability"),
            ("4010", "Service Revenue", "revenue"), ("4040", "FX Gain", "revenue"), ("5060", "FX Loss", "expense"),
        })
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO chart_of_accounts (id, tenant_id, account_code, account_name, account_type, created_at, updated_at)
                VALUES (@id, @tid, @code, @name, @type, now(), now())
                """,
                new { id = Guid.NewGuid(), tid, code, name, type });
        }
    }

    private static Task InsertUsdInvoiceAsync(NpgsqlConnection conn, Guid tid, Guid id, string number, decimal rate) =>
        conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount, discount_amount, fx_rate,
                 fx_rate_used, fx_rate_source, status, issued_date, due_date, outstanding_balance, currency,
                 is_deleted, created_at, updated_at)
            VALUES (@id, @tid, @number, 1000, 1000, 0, 0, 0, 1, @rate, 'live', 'sent', now(), now() - interval '40 days',
                    1000, 'USD', false, now(), now())
            """,
            new { id, tid, number, rate });

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tid) =>
        await conn.ExecuteAsync(
            """
            DELETE FROM journal_entry_lines WHERE tenant_id = @tid;
            DELETE FROM journal_entries     WHERE tenant_id = @tid;
            DELETE FROM payments            WHERE tenant_id = @tid;
            DELETE FROM invoices            WHERE tenant_id = @tid;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @tid;
            DELETE FROM tenants             WHERE id        = @tid;
            """,
            new { tid });

    [SkippableFact]
    public async Task UsdInvoice_PaidAtHigherRate_PostsOneBalancedEntryWithFxGain_AndReportsShowIt()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tid = Guid.NewGuid(); var userId = Guid.NewGuid();
        var invoiceA = Guid.NewGuid(); var invoiceB = Guid.NewGuid(); var paymentId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedAsync(conn, tid);

        try
        {
            // Given: a USD invoice for $1,000 at ₱56/USD, and a second one booked at ₱58/USD
            await InsertUsdInvoiceAsync(conn, tid, invoiceA, "INV-FX-A", 56m);
            await InsertUsdInvoiceAsync(conn, tid, invoiceB, "INV-FX-B", 58m);

            var svc = new AutoJournalService(new LedgerService(Dapper()));

            await using (var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync())
            {
                await svc.GenerateInvoiceJournalAsync(invoiceA, userId, tx);
                await tx.CommitAsync();
            }

            // When: payment is received at ₱58/USD
            await conn.ExecuteAsync(
                """
                INSERT INTO payments (id, tenant_id, reference_number, amount, paid_at, invoice_id, fx_rate, foreign_amount,
                                      is_deleted, created_at, updated_at)
                VALUES (@id, @tid, 'PAY-FX', 58000, now(), @inv, 58, 1000, false, now(), now())
                """,
                new { id = paymentId, tid, inv = invoiceA });

            await using (var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync())
            {
                await svc.GeneratePaymentJournalAsync(paymentId, userId, tx);
                await tx.CommitAsync();
            }

            // Then: ONE payment entry — DR Cash ₱58,000 | CR AR ₱56,000 | CR FX Gain ₱2,000
            var entries = (await conn.QueryAsync<Guid>(
                "SELECT id FROM journal_entries WHERE tenant_id = @tid AND reference_type = 'payment' AND reference_id = @paymentId",
                new { tid, paymentId })).ToList();
            var entryId = Assert.Single(entries);

            var lines = (await conn.QueryAsync<(string Code, long Debit, long Credit)>(
                """
                SELECT coa.account_code, jel.debit_amount, jel.credit_amount
                FROM journal_entry_lines jel JOIN chart_of_accounts coa ON coa.id = jel.chart_of_account_id
                WHERE jel.journal_entry_id = @entryId
                """, new { entryId })).ToList();

            Assert.Equal(3, lines.Count);
            Assert.Contains(lines, l => l.Code == "1010" && l.Debit  == 5_800_000);
            Assert.Contains(lines, l => l.Code == "1020" && l.Credit == 5_600_000);
            Assert.Contains(lines, l => l.Code == "4040" && l.Credit ==   200_000);

            // And: the invoice journal booked AR at ₱56,000 (not $1,000 as if PHP)
            var arDebit = await conn.ExecuteScalarAsync<long>(
                """
                SELECT jel.debit_amount FROM journal_entry_lines jel
                JOIN journal_entries je ON je.id = jel.journal_entry_id
                JOIN chart_of_accounts coa ON coa.id = jel.chart_of_account_id
                WHERE je.tenant_id = @tid AND je.reference_type = 'invoice' AND coa.account_code = '1020'
                """, new { tid });
            Assert.Equal(5_600_000, arDebit);

            var reports = new ReportsController(
                new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options, new StubTenant(tid)),
                Dapper(), new StubTenant(tid), new FixedRates(56m), new FxGainLossService(), new NoopEmail());

            // Scenario: FX gain/loss appears in the P&L
            var pl = Assert.IsType<ConsolidatedPLResponse>(Assert.IsType<OkObjectResult>(
                await reports.GetConsolidatedPL(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1))).Value);

            Assert.Equal(200_000, pl.Rows.Single(r => r.AccountCode == "4040").TotalAmount);

            // Scenario: P&L foreign row shows USD amount, PHP equivalent and rate used
            var usd = pl.ForeignDetails!.Single(d => d.AccountCode == "4010");
            Assert.Equal("USD", usd.Currency);
            Assert.Equal(100_000, usd.OriginalAmountCentavos);   // $1,000.00
            Assert.Equal(5_600_000, usd.PhpEquivalentCentavos);  // ₱56,000.00
            Assert.Equal(56m, usd.FxRateUsed);

            // Scenario: unrealized FX loss on an invoice at ₱58 when today's rate is ₱56
            var ar = Assert.IsType<ArAgingResponse>(Assert.IsType<OkObjectResult>(await reports.GetArAging()).Value);
            var item = ar.Items.Single(i => i.InvoiceNumber == "INV-FX-B");
            Assert.Equal(58m, item.FxRateUsed);
            Assert.Equal(5_800_000, item.PhpEquivalentCentavos);
            Assert.Equal(200_000, item.UnrealizedLossCentavos);
            Assert.Equal(0, item.UnrealizedGainCentavos);
        }
        finally
        {
            await CleanupAsync(conn, tid);
        }
    }

    [SkippableFact]
    public async Task EditingDraftInvoice_RestampsFxData_AndHonoursManualOverride()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tid = Guid.NewGuid(); var invoiceId = Guid.NewGuid(); var clientId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedAsync(conn, tid);

        try
        {
            // The live USD→PHP rate on this database (the repository reads the latest exchange_rates row)
            var live = (await new CurrencyService(Dapper()).GetLatestRatesAsync())["USD"];

            // Given: a draft PHP invoice (no FX data)
            await conn.ExecuteAsync(
                """
                INSERT INTO invoices (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount, discount_amount,
                                      fx_rate, status, issued_date, outstanding_balance, currency, is_deleted, created_at, updated_at)
                VALUES (@id, @tid, 'INV-DRAFT', 100, 100, 0, 0, 0, 1, 'draft', now(), 100, 'PHP', false, now(), now())
                """, new { id = invoiceId, tid });

            var repo = new InvoiceRepository(Dapper(), new ChainHashService(Dapper()), new StubTenant(tid), new InvoiceNumberService());
            var lines = new List<InvoiceLineItem> { new() { Description = "Work", Quantity = 1, UnitPrice = 1000m } };

            // When: it is edited into a USD invoice → the live rate and PHP total are stamped
            Assert.True(await repo.UpdateAsync(invoiceId, tid, clientId, "USD", 0m, 0m, null, null, lines));
            var row = await conn.QuerySingleAsync<(decimal? Used, string? Source, decimal? Live, long? Php)>(
                "SELECT fx_rate_used, fx_rate_source, fx_rate_live, php_equivalent_total FROM invoices WHERE id = @invoiceId", new { invoiceId });
            Assert.Equal(live, row.Used);
            Assert.Equal("live", row.Source);
            Assert.Equal(live, row.Live);
            Assert.Equal((long)Math.Round(1000m * live * 100, MidpointRounding.AwayFromZero), row.Php);

            // When: edited again with a manual override → custom rate used, live rate kept
            Assert.True(await repo.UpdateAsync(invoiceId, tid, clientId, "USD", 0m, 0m, null, null, lines, fxRateOverride: 58.50m));
            row = await conn.QuerySingleAsync<(decimal? Used, string? Source, decimal? Live, long? Php)>(
                "SELECT fx_rate_used, fx_rate_source, fx_rate_live, php_equivalent_total FROM invoices WHERE id = @invoiceId", new { invoiceId });
            Assert.Equal(58.50m, row.Used);
            Assert.Equal("manual", row.Source);
            Assert.Equal(live, row.Live);
            Assert.Equal(58_500_00L, row.Php);

            // When: edited back to PHP → FX data cleared
            Assert.True(await repo.UpdateAsync(invoiceId, tid, clientId, "PHP", 0m, 0m, null, null, lines));
            row = await conn.QuerySingleAsync<(decimal? Used, string? Source, decimal? Live, long? Php)>(
                "SELECT fx_rate_used, fx_rate_source, fx_rate_live, php_equivalent_total FROM invoices WHERE id = @invoiceId", new { invoiceId });
            Assert.Null(row.Used); Assert.Null(row.Source); Assert.Null(row.Live); Assert.Null(row.Php);
        }
        finally
        {
            await conn.ExecuteAsync("DELETE FROM invoice_line_items WHERE tenant_id = @tid", new { tid });
            await CleanupAsync(conn, tid);
        }
    }
}
