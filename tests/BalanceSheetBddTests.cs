using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-95 Balance Sheet — pure calculator scenarios (no database needed).</summary>
public class BalanceSheetBddTests
{
    private static readonly DateOnly AsOf = new(2026, 6, 30);
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);

    private static LedgerBalanceRaw L(string code, string type, long dr, long cr, long pdr = 0, long pcr = 0) =>
        new(Guid.NewGuid(), code, $"Acct {code}", type, dr, cr, pdr, pcr);

    private static BalanceSheetResponse Build(IEnumerable<LedgerBalanceRaw> cur, IEnumerable<LedgerBalanceRaw>? cmp = null) =>
        BalanceSheetCalculator.Build(cur, cmp, AsOf, cmp is null ? null : new DateOnly(2025, 12, 31), "PHP", Now);

    [Fact]
    public void Given_balanced_ledger_Then_assets_equal_liabilities_plus_equity()
    {
        var r = Build([
            L("1000", "asset", 1_000_000, 0),
            L("2000", "liability", 0, 300_000),
            L("3000", "equity", 0, 500_000),
            L("4000", "revenue", 0, 400_000),
            L("5000", "expense", 200_000, 0),
        ]);
        Assert.Equal(1_000_000, r.Totals.Assets);
        Assert.Equal(300_000, r.Totals.Liabilities);
        Assert.Equal(700_000, r.Totals.Equity); // 500k + 200k current year earnings
        Assert.Equal(0, r.Totals.Difference);
        Assert.True(r.IsBalanced);
        Assert.True(r.HasData);
    }

    [Fact]
    public void Given_prior_year_earnings_Then_split_between_retained_and_current()
    {
        var r = Build([
            L("1000", "asset", 1_000, 0),
            L("4000", "revenue", 0, 1_000, 0, 600), // 600 earned before the fiscal year
        ]);
        var equity = r.Sections.Single(s => s.Key == "equity");
        Assert.Equal(600, equity.Accounts.Single(a => a.Name.StartsWith("Retained")).Balance);
        Assert.Equal(400, equity.Accounts.Single(a => a.Name.StartsWith("Current year")).Balance);
    }

    [Fact]
    public void Given_contra_asset_Then_it_shows_negative()
    {
        var r = Build([L("1000", "asset", 1_000, 0), L("1150", "asset", 0, 250)]);
        Assert.Equal(-250, r.Sections.Single(s => s.Key == "non_current_assets").Accounts.Single().Balance);
        Assert.Equal(750, r.Totals.Assets);
    }

    [Theory]
    [InlineData("asset", "1099", "current_assets")]
    [InlineData("asset", "1100", "non_current_assets")]
    [InlineData("liability", "2499", "current_liabilities")]
    [InlineData("liability", "2500", "non_current_liabilities")]
    [InlineData("equity", "3000", "equity")]
    [InlineData("revenue", "4000", "")]
    public void Section_mapping_follows_type_and_code_range(string type, string code, string expected) =>
        Assert.Equal(expected, BalanceSheetCalculator.SectionOf(type, code));

    [Fact]
    public void Given_unbalanced_ledger_Then_difference_is_reported()
    {
        var r = Build([L("1000", "asset", 1_000, 0), L("2000", "liability", 0, 900)]);
        Assert.False(r.IsBalanced);
        Assert.Equal(100, r.Totals.Difference);
    }

    [Fact]
    public void Given_empty_ledger_Then_no_data_flag_and_zero_totals()
    {
        var r = Build([]);
        Assert.False(r.HasData);
        Assert.Equal(0, r.Totals.Assets);
        Assert.True(r.IsBalanced);
    }

    [Fact]
    public void Given_comparison_Then_compare_columns_and_union_of_accounts()
    {
        var id = Guid.NewGuid();
        var cur = new[] { new LedgerBalanceRaw(id, "1000", "Cash", "asset", 500, 0, 0, 0) };
        var cmp = new[]
        {
            new LedgerBalanceRaw(id, "1000", "Cash", "asset", 300, 0, 0, 0),
            new LedgerBalanceRaw(Guid.NewGuid(), "1010", "Old", "asset", 40, 0, 0, 0),
        };
        var r = Build(cur, cmp);
        var ca = r.Sections.Single(s => s.Key == "current_assets");
        Assert.Equal(2, ca.Accounts.Count);
        Assert.Equal(300, ca.Accounts.Single(a => a.Code == "1000").CompareBalance);
        Assert.Equal(0, ca.Accounts.Single(a => a.Code == "1010").Balance);
        Assert.Equal(340, r.CompareTotals!.Assets);
    }

    [Fact]
    public void Property_random_balanced_journals_always_give_zero_difference()
    {
        var rnd = new Random(95);
        for (var run = 0; run < 200; run++)
        {
            var types = new[] { ("1000", "asset"), ("1200", "asset"), ("2000", "liability"), ("2600", "liability"),
                                ("3000", "equity"), ("4000", "revenue"), ("5000", "expense") };
            var dr = new long[types.Length];
            var cr = new long[types.Length];
            for (var j = 0; j < rnd.Next(1, 40); j++)
            {
                var a = rnd.Next(types.Length);
                var b = rnd.Next(types.Length);
                var amt = rnd.Next(1, 1_000_000);
                dr[a] += amt; cr[b] += amt; // every journal balances
            }
            var lines = types.Select((t, i) => L(t.Item1, t.Item2, dr[i], cr[i], 0, 0));
            Assert.Equal(0, Build(lines).Totals.Difference);
        }
    }

    [Fact]
    public void Controller_requires_ReportsRead_policy_and_exports_exist()
    {
        var attr = typeof(ReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single();
        Assert.Equal(Authorization.Policies.ReportsRead, attr.Policy);
        Assert.NotNull(typeof(ReportsController).GetMethod("GetBalanceSheet"));
        Assert.NotNull(typeof(ReportsController).GetMethod("ExportBalanceSheet"));
    }
}
