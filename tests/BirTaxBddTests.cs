using ClosedXML.Excel;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Services.Tax;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// CRVA-97 BIR tax summaries — table-driven scenarios for tax-advisor review (see docs/tax/bir-scenarios.md).
/// Rates are PROPOSED (12% VAT, 3% percentage tax) and passed in as configuration.
/// </summary>
public class BirTaxBddTests
{
    private static readonly BirTaxProfile Vat = new(true, 0.12m, 0.03m);
    private static readonly BirTaxProfile NonVat = new(false, 0.12m, 0.03m);
    private static readonly DateOnly From = new(2026, 4, 1);
    private static readonly DateOnly To = new(2026, 6, 30);

    private static BirInvoice Inv(decimal net, decimal tax, string? treatment = null, decimal fx = 1m, string cur = "PHP", bool noTin = false, string no = "INV-1") =>
        new(Guid.NewGuid(), no, new DateOnly(2026, 5, 1), "Client", cur, net, tax, tax > 0 ? 0.12m : 0m, fx, treatment, noTin);

    private static BirReport Build(BirTaxProfile p, BirInvoice[] inv, BirPurchase[]? pur = null, BirLedgerAccount[]? led = null) =>
        BirTaxCalculator.Build(p, inv, pur ?? [], led ?? [], From, To, "PHP", DateTimeOffset.UtcNow);

    [Fact] // AC-104-1 / TC-104-1
    public void Vat_inclusive_112000_gives_base_100000_and_output_vat_12000()
    {
        var r = Build(Vat, [Inv(100_000m, 12_000m)]);
        Assert.Equal(10_000_000, r.Vat!.VatableSales);
        Assert.Equal(1_200_000, r.Vat.OutputVat);
    }

    [Fact] // AC-104-2 / TC-104-2
    public void Input_vat_exceeding_output_is_creditable()
    {
        var purchase = new BirPurchase(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 5, 2), "JE-1", "5030 Rent", 11_200_000 * 2); // gross ₱224,000 → input ₱24,000
        var r = Build(Vat, [Inv(100_000m, 12_000m)], [purchase]);
        Assert.Equal(2_400_000, r.Vat!.InputVat);
        Assert.Equal(-1_200_000, r.Vat.VatPayable);
        Assert.True(r.Vat.IsCreditable);
    }

    [Fact]
    public void Output_greater_than_input_is_payable()
    {
        var purchase = new BirPurchase(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 5, 2), "JE-1", "5030 Rent", 1_120_000); // input ₱1,200
        var r = Build(Vat, [Inv(100_000m, 12_000m)], [purchase]);
        Assert.Equal(1_200_000 - 120_000, r.Vat!.VatPayable);
        Assert.False(r.Vat.IsCreditable);
    }

    [Fact] // AC-104-3 / TC-104-3
    public void Non_vat_tenant_gets_percentage_tax_and_no_vat_section()
    {
        var r = Build(NonVat, [Inv(100_000m, 0m, "exempt")]);
        Assert.Null(r.Vat);
        Assert.Equal(10_000_000, r.PercentageTax!.GrossReceipts);
        Assert.Equal(300_000, r.PercentageTax.Tax);
    }

    [Fact] // AC-104-4 / TC-104-4
    public void Zero_rated_and_exempt_have_own_lines_and_no_output_vat()
    {
        var r = Build(Vat, [Inv(50_000m, 0m, "zero_rated", no: "A"), Inv(30_000m, 0m, "exempt", no: "B")]);
        Assert.Equal(5_000_000, r.Vat!.ZeroRatedSales);
        Assert.Equal(3_000_000, r.Vat.ExemptSales);
        Assert.Equal(0, r.Vat.OutputVat);
        Assert.Equal(0, r.Vat.VatableSales);
    }

    [Fact] // AC-104-5 / TC-104-5
    public void Drilldown_rows_sum_exactly_to_each_total()
    {
        var invoices = new[]
        {
            Inv(33.33m, 4.00m, no: "A"), Inv(66.67m, 8.00m, no: "B"), Inv(10m, 0m, "zero_rated", no: "C"),
            Inv(20m, 0m, "exempt", no: "D"), Inv(5m, 0m, no: "E"), Inv(100m, 12m, fx: 56.789m, cur: "USD", no: "F"),
        };
        var purchases = new[]
        {
            new BirPurchase(Guid.NewGuid(), Guid.NewGuid(), From, "J1", "x", 11_233), new BirPurchase(Guid.NewGuid(), Guid.NewGuid(), From, "J2", "y", 99_999),
        };
        var ledger = new[]
        {
            new BirLedgerAccount(Guid.NewGuid(), "4010", "Rev", "revenue", 1_000_000), new BirLedgerAccount(Guid.NewGuid(), "5030", "Rent", "expense", 400_000),
        };
        var r = Build(Vat, invoices, purchases, ledger);
        long Sum(string s) => BirTaxCalculator.Drilldown(s, Vat, invoices, purchases, ledger).Sum(x => x.AmountCentavos);

        Assert.Equal(r.Vat!.VatableSales, Sum("vatable_sales"));
        Assert.Equal(r.Vat.ZeroRatedSales, Sum("zero_rated_sales"));
        Assert.Equal(r.Vat.ExemptSales, Sum("exempt_sales"));
        Assert.Equal(r.Vat.UnclassifiedSales, Sum("unclassified_sales"));
        Assert.Equal(r.Vat.OutputVat, Sum("output_vat"));
        Assert.Equal(r.Vat.InputVat, Sum("input_vat"));
        Assert.Equal(r.IncomeTaxBase.GrossIncome, Sum("gross_income"));
        Assert.Equal(r.IncomeTaxBase.AllowableExpenses, Sum("allowable_expenses"));
        Assert.Equal(600_000, r.IncomeTaxBase.TaxableIncomeEstimate);

        var np = Build(NonVat, invoices);
        Assert.Equal(np.PercentageTax!.GrossReceipts, Sum("gross_receipts"));
    }

    [Fact] // AC-104-6 / TC-104-6
    public void Invoice_without_treatment_is_flagged_and_counted_as_unclassified()
    {
        var r = Build(Vat, [Inv(1_000m, 0m, no: "NOTAX")]);
        Assert.Equal(100_000, r.Vat!.UnclassifiedSales);
        Assert.Contains(r.DataQuality, q => q.Code == "no_tax_treatment" && q.Reference == "NOTAX");
    }

    [Fact]
    public void Quality_flags_tax_on_exempt_vatable_without_tax_and_missing_client_tin()
    {
        var r = Build(Vat, [Inv(100m, 12m, "exempt", no: "X"), Inv(100m, 0m, "vatable", no: "Y"), Inv(100m, 12m, noTin: true, no: "Z")]);
        Assert.Contains(r.DataQuality, q => q.Code == "tax_on_non_vatable" && q.Reference == "X");
        Assert.Contains(r.DataQuality, q => q.Code == "vatable_without_tax" && q.Reference == "Y");
        Assert.Contains(r.DataQuality, q => q.Code == "client_missing_tin" && q.Reference == "Z");
    }

    [Fact] // TC-104-9
    public void Foreign_currency_invoice_converts_at_stored_rate_half_up()
    {
        var r = Build(Vat, [Inv(100m, 12m, fx: 56.785m, cur: "USD")]);
        Assert.Equal(567_850, r.Vat!.VatableSales);   // 100 × 56.785 × 100
        Assert.Equal(68_142, r.Vat.OutputVat);        // 12 × 56.785 = 681.42 → centavos
    }

    [Theory]
    [InlineData(112_000, 0.12, 100_000, 12_000)]
    [InlineData(1, 0.12, 1, 0)]
    [InlineData(100, 0.12, 89, 11)]  // 89.2857 → 89
    [InlineData(105, 0.12, 94, 11)]  // 93.75 → 94
    public void SplitInclusive_rounds_half_up_and_adds_back(long gross, double rate, long net, long vat)
    {
        var (n, v) = BirTaxCalculator.SplitInclusive(gross, (decimal)rate);
        Assert.Equal(net, n);
        Assert.Equal(vat, v);
        Assert.Equal(gross, n + v);
    }

    [Fact]
    public void Rates_come_from_the_profile_not_constants()
    {
        var r = Build(new BirTaxProfile(false, 0.12m, 0.01m), [Inv(100_000m, 0m, "exempt")]);
        Assert.Equal(100_000, r.PercentageTax!.Tax);
    }

    [Fact]
    public void Controller_is_restricted_to_owner_and_accountant_and_tin_is_masked()
    {
        var attr = typeof(BirReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal(Policies.AccountantOrAbove, attr.Policy);
        Assert.Equal("***-***-789", TinMask.Mask("123-456-789"));
        Assert.DoesNotContain("123-456", TinMask.Mask("123-456-789"));
    }

    [Fact] // AC-104-7 / TC-104-7
    public void Export_contains_disclaimer_on_every_sheet()
    {
        var r = Build(Vat, [Inv(100m, 12m)]);
        using var wb = new XLWorkbook();
        BirExport.BuildWorkbook(wb, r, "Acme");
        Assert.NotEmpty(wb.Worksheets);
        foreach (var ws in wb.Worksheets)
            Assert.Contains(ws.CellsUsed(), c => c.GetString() == BirDisclaimer.Text);
    }
}
