using Coeurva.Api.DTOs.Dashboard;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: PHP Base Currency
///
///   Scenario 1 — New tenant defaults to PHP
///     Given a new tenant is registered
///     When I view the dashboard
///     Then all amounts display the ₱ symbol and default currency is "PHP — Philippine Peso"
///
///   Scenario 2 — Dashboard totals always in PHP
///     Given invoices exist in USD and PHP
///     When I view the Dashboard
///     Then all summary cards show totals converted to PHP
/// </summary>
public class PhpBaseCurrencyBddTests
{
    // ── Stubs ─────────────────────────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("bbbb0000-0000-0000-0000-000000000001");

    private sealed class StubTenantContext(Guid tenantId) : ITenantContext
    {
        private readonly Entities.Tenant _tenant = new() { Id = tenantId, Name = "Test Tenant", Slug = "test" };
        public Entities.Tenant? Tenant     => _tenant;
        public Guid?  TenantId             => tenantId;
        public bool   HasTenant            => true;
        public Guid?  ActiveSubAccountId   => null;
        public void   SetTenant(Entities.Tenant t) { }
        public void   SetSubAccountId(Guid? subAccountId) { }
    }

    private sealed class StubDashboardRepository(DashboardSummaryDto summary) : IDashboardRepository
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(summary);

        public Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<RevenueTrendPointDto>());

        public Task<IEnumerable<ActivityItemDto>> GetActivityAsync(Guid tenantId, int limit, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<ActivityItemDto>());

        public Task<IEnumerable<OverdueAlertDto>> GetOverdueAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<OverdueAlertDto>());
    }

    private static Controllers.DashboardController BuildController(IDashboardRepository repo)
    {
        var controller = new Controllers.DashboardController(repo, new StubTenantContext(FixedTenantId));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static string SourceOf(params string[] pathParts)
    {
        var parts = new[] { AppContext.BaseDirectory, "..", "..", "..", ".." }.Concat(pathParts).ToArray();
        var path = Path.GetFullPath(Path.Combine(parts));
        return File.ReadAllText(path);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — New tenant defaults to PHP
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a new tenant is registered,
    /// When the tenant row is inserted,
    /// Then default_currency is hardcoded to "PHP" — new tenants never start on
    /// a foreign currency regardless of what the signup form might one day allow.
    /// </summary>
    [Fact]
    public void Scenario1_RegisterAsync_HardcodesDefaultCurrencyToPhp()
    {
        var src = SourceOf("backend", "Services", "AuthService.cs");

        Assert.Contains("INSERT INTO tenants", src);
        Assert.Contains("default_currency", src);
        Assert.Contains("DefaultCurrency = \"PHP\"", src);
    }

    /// <summary>CurrencyService.FormatAmount renders PHP centavos with the ₱ symbol.</summary>
    [Theory]
    [InlineData(10_000_00L, "PHP", "₱")]
    [InlineData(         0L, "PHP", "₱")]
    public void Scenario1_FormatAmount_UsesPhpSymbol(long centavos, string currency, string expectedSymbol)
    {
        var formatted = new CurrencyService(null!).FormatAmount(centavos, currency);
        Assert.StartsWith(expectedSymbol, formatted);
    }

    /// <summary>
    /// The frontend's currency label helper renders "PHP — Philippine Peso" —
    /// the exact string a new tenant should see next to their dashboard totals.
    /// </summary>
    [Fact]
    public void Scenario1_FrontendCurrencyUtil_HasPhpPhilippinePesoLabel()
    {
        var src = SourceOf("frontend", "src", "utils", "currency.ts");

        Assert.Contains("PHP: 'Philippine Peso'", src);
        Assert.Contains("`${currency} — ${name}`", src);
    }

    /// <summary>
    /// The Dashboard page renders the tenant's default-currency label so a new
    /// tenant sees "PHP — Philippine Peso" without navigating to Settings.
    /// </summary>
    [Fact]
    public void Scenario1_DashboardPage_RendersDefaultCurrencyLabel()
    {
        var src = SourceOf("frontend", "src", "pages", "DashboardPage.tsx");

        Assert.Contains("getCurrencyLabel(tenant?.defaultCurrency || 'PHP')", src);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Dashboard totals always in PHP
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given the DashboardRepository sums invoice balances across currencies,
    /// Then every summed query passes the row's currency through
    /// ICurrencyService.ToPhpCentavos before aggregating — the DB never has to
    /// do the FX math, and results are always expressed in PHP centavos.
    /// </summary>
    [Fact]
    public void Scenario2_RepositorySource_ConvertsEveryAmountToPhpBeforeSumming()
    {
        var src = SourceOf("backend", "Repositories", "DashboardRepository.cs");

        Assert.True(
            src.Split("currencyService.ToPhpCentavos").Length - 1 >= 3,
            "Expected at least 3 currencyService.ToPhpCentavos conversions — revenue, outstanding and overdue must each be converted before summing");
    }

    /// <summary>
    /// Given a USD invoice balance and a PHP invoice balance,
    /// When each is converted via ToPhpCentavos and summed,
    /// Then the total equals the PHP amount plus the USD amount at the static FX rate —
    /// proving mixed-currency invoices roll up into a single PHP figure.
    /// </summary>
    [Fact]
    public void Scenario2_MixedCurrencyInvoices_SumToCorrectPhpTotal()
    {
        var currencyService = new CurrencyService(null!);

        // ₱10,000 PHP invoice + $100 USD invoice (USD → ₱56 static rate)
        var phpInvoice = currencyService.ToPhpCentavos(10_000m, "PHP");
        var usdInvoice = currencyService.ToPhpCentavos(100m, "USD");
        var total = phpInvoice + usdInvoice;

        Assert.Equal(10_000_00L, phpInvoice);
        Assert.Equal(100m * 56m * 100m, usdInvoice);
        Assert.Equal(10_000_00L + (long)(100m * 56m * 100m), total);
    }

    /// <summary>
    /// Given a DashboardSummaryDto already expressed in PHP centavos (as produced
    /// by the repository after converting USD + PHP invoices),
    /// When GetSummary is called,
    /// Then the controller returns those PHP-centavo totals unchanged — it performs
    /// no currency logic of its own, so conversion correctness lives entirely in
    /// the repository/CurrencyService layer tested above.
    /// </summary>
    [Fact]
    public async Task Scenario2_SummaryAction_ReturnsRepositorysPhpConvertedTotals()
    {
        // Simulates: ₱10,000 PHP invoice + $100 USD invoice already summed to PHP centavos
        var expectedOutstanding = 10_000_00L + (long)(100m * 56m * 100m);
        var summary = new DashboardSummaryDto(
            RevenueMtdCentavos:  0L,
            OutstandingCentavos: expectedOutstanding,
            OverdueCentavos:     0L,
            OverdueCount:        0,
            PaidMtd:             0,
            ClientCount:         2,
            OutstandingTotal:    0m);

        var repo = new StubDashboardRepository(summary);
        var result = (OkObjectResult)await BuildController(repo).GetSummary(CancellationToken.None);
        var dto = Assert.IsType<DashboardSummaryDto>(result.Value);

        Assert.Equal(expectedOutstanding, dto.OutstandingCentavos);
    }

    /// <summary>The outstanding-balance query selects invoice currency so it can be converted, never assumes PHP.</summary>
    [Fact]
    public void Scenario2_OutstandingQuery_SelectsInvoiceCurrencyColumn()
    {
        Assert.Contains("i.outstanding_balance, i.currency", SourceOf("backend", "Repositories", "DashboardRepository.cs"));
    }
}
