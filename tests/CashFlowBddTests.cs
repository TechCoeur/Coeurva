using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-96 Cash Flow — pure calculator scenarios (no database needed).</summary>
public class CashFlowBddTests
{
    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 6, 30);

    // (code, name, type) used across tests
    private static CashFlowRaw R(string code, string name, string type, long dr, long cr, long odr = 0, long ocr = 0, string? cat = null) =>
        new(Guid.NewGuid(), code, name, type, cat, odr, ocr, dr, cr);

    private static CashFlowResponse Build(params CashFlowRaw[] rows) =>
        CashFlowCalculator.Build(rows, From, To, "PHP", DateTimeOffset.UtcNow);

    [Fact]
    public void Paid_invoice_in_period_operating_cash_equals_cash_received()
    {
        // invoice 1000 (Dr AR, Cr revenue) then paid 1000 (Dr cash, Cr AR)
        var r = Build(
            R("1010", "Cash", "asset", 1000, 0),
            R("1020", "Accounts Receivable", "asset", 1000, 1000),
            R("4010", "Service Revenue", "revenue", 0, 1000));
        Assert.Equal(1000, r.Operating.NetIncome);
        Assert.Equal(1000, r.Operating.Total);
        Assert.Equal(1000, r.ClosingCash);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Unpaid_invoice_is_removed_from_operating_cash_via_receivable_change()
    {
        var r = Build(
            R("1020", "Accounts Receivable", "asset", 500, 0),
            R("4010", "Service Revenue", "revenue", 0, 500),
            R("1010", "Cash", "asset", 0, 0));
        Assert.Equal(500, r.Operating.NetIncome);
        Assert.Equal(-500, r.Operating.WorkingCapital.Single().Amount);
        Assert.Equal(0, r.Operating.Total);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Asset_purchase_for_cash_is_an_investing_outflow()
    {
        var r = Build(R("1010", "Cash", "asset", 0, 300), R("1100", "Fixed Assets", "asset", 300, 0));
        Assert.Equal(-300, r.Investing.Total);
        Assert.Equal(-300, r.NetChange);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Owner_capital_injection_is_a_financing_inflow()
    {
        var r = Build(R("1010", "Cash", "asset", 800, 0), R("3010", "Owner's Capital", "equity", 0, 800));
        Assert.Equal(800, r.Financing.Total);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Depreciation_is_added_back_and_accumulated_depreciation_is_not_investing()
    {
        // Dr Depreciation expense 100 / Cr Accumulated depreciation 100, plus 400 revenue received in cash
        var r = Build(
            R("1010", "Cash", "asset", 400, 0),
            R("4010", "Service Revenue", "revenue", 0, 400),
            R("5090", "Depreciation Expense", "expense", 100, 0),
            R("1190", "Accumulated Depreciation", "asset", 0, 100));
        Assert.Equal(300, r.Operating.NetIncome);
        Assert.Equal(100, r.Operating.Adjustments.Single().Amount); // accumulated depreciation credit = add-back
        Assert.Equal(400, r.Operating.Total);
        Assert.Empty(r.Investing.Items);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Loan_drawdown_is_financing_and_current_payables_are_working_capital()
    {
        var r = Build(
            R("1010", "Cash", "asset", 1000, 0),
            R("2510", "Bank Loan", "liability", 0, 1000),
            R("2010", "Accounts Payable", "liability", 0, 250),
            R("5030", "Rent Expense", "expense", 250, 0));
        Assert.Equal(1000, r.Financing.Total);
        Assert.Equal(250, r.Operating.WorkingCapital.Single().Amount);
        Assert.Equal(-250, r.Operating.NetIncome);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Opening_cash_comes_from_entries_before_the_period()
    {
        var r = Build(R("1010", "Cash", "asset", 100, 0, odr: 900), R("4010", "Service Revenue", "revenue", 0, 100));
        Assert.Equal(900, r.OpeningCash);
        Assert.Equal(1000, r.ClosingCash);
        Assert.Equal(100, r.NetChange);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Unmapped_account_is_surfaced_not_dropped()
    {
        var r = Build(R("1010", "Cash", "asset", 0, 200), R("1050", "Mystery clearing", "asset", 200, 0, cat: "bogus"));
        Assert.Single(r.Uncategorised.Items);
        Assert.Equal(-200, r.Uncategorised.Total);
        Assert.True(r.IsReconciled);
    }

    [Fact]
    public void Category_override_wins_over_default()
    {
        var r = Build(R("1010", "Cash", "asset", 0, 200), R("1030", "Inventory", "asset", 200, 0, cat: "investing"));
        Assert.Equal(-200, r.Investing.Total);
        Assert.Empty(r.Operating.WorkingCapital);
    }

    [Fact]
    public void Empty_ledger_has_no_data()
    {
        var r = Build();
        Assert.False(r.HasData);
        Assert.Equal(0, r.ClosingCash);
    }

    [Fact]
    public void Random_balanced_ledgers_reconcile_and_tie_to_balance_sheet_cash()
    {
        var rnd = new Random(96);
        var chart = new (string Code, string Name, string Type)[]
        {
            ("1010","Cash","asset"),("1020","Accounts Receivable","asset"),("1030","Inventory","asset"),("1100","Fixed Assets","asset"),
            ("1190","Accumulated Depreciation","asset"),("2010","Accounts Payable","liability"),("2510","Bank Loan","liability"),
            ("3010","Owner's Capital","equity"),("4010","Service Revenue","revenue"),("5030","Rent Expense","expense"),("5090","Depreciation Expense","expense"),
        };
        for (var run = 0; run < 50; run++)
        {
            var od = new long[chart.Length]; var oc = new long[chart.Length];
            var md = new long[chart.Length]; var mc = new long[chart.Length];
            for (var j = 0; j < rnd.Next(5, 60); j++)
            {
                var a = rnd.Next(chart.Length); var b = rnd.Next(chart.Length);
                var amt = rnd.Next(1, 500_000);
                if (rnd.Next(2) == 0) { od[a] += amt; oc[b] += amt; } else { md[a] += amt; mc[b] += amt; }
            }
            var cf = Build(chart.Select((c, i) => R(c.Code, c.Name, c.Type, md[i], mc[i], od[i], oc[i])).ToArray());
            Assert.Equal(0, cf.ReconciliationDifference);

            var bs = BalanceSheetCalculator.Build(
                chart.Select((c, i) => new LedgerBalanceRaw(Guid.NewGuid(), c.Code, c.Name, c.Type, od[i] + md[i], oc[i] + mc[i], 0, 0)),
                null, To, null, "PHP", DateTimeOffset.UtcNow);
            var bsCash = bs.Sections.Single(s => s.Key == "current_assets").Accounts.Single(a => a.Code == "1010").Balance;
            Assert.Equal(bsCash, cf.ClosingCash);
        }
    }

    [Fact]
    public void Controller_uses_ReportsRead_and_exposes_cash_flow_endpoints()
    {
        var attr = typeof(ReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal(Authorization.Policies.ReportsRead, attr.Policy);
        Assert.NotNull(typeof(ReportsController).GetMethod("GetCashFlow"));
        Assert.NotNull(typeof(ReportsController).GetMethod("ExportCashFlow"));
    }

    [Theory]
    [InlineData("expense", "5090", "Depreciation Expense", "non_cash")]
    [InlineData("asset", "1010", "Cash", "cash")]
    [InlineData("asset", "1020", "Accounts Receivable", "working_capital")]
    [InlineData("asset", "1100", "Fixed Assets", "investing")]
    [InlineData("liability", "2010", "Accounts Payable", "working_capital")]
    [InlineData("liability", "2600", "Loan", "financing")]
    [InlineData("equity", "3010", "Capital", "financing")]
    public void Default_categories(string type, string code, string name, string expected) =>
        Assert.Equal(expected, CashFlowCalculator.DefaultCategory(type, code, name));
}
