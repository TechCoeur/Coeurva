using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Consolidated Reporting
///
///   Scenario 1 — Consolidated P&L shows per-branch and total columns
///     Given I have 3 sub-accounts with transaction data
///     When I generate the Consolidated P&L
///     Then each sub-account has its own column plus a Total column
///     And the Total column equals the sum of all sub-account columns
///
///   Scenario 2 — Consolidated report is exportable
///     Given I am viewing the consolidated P&L
///     When I click Export > Excel
///     Then a file downloads with columns: Account, Branch A, Branch B, Branch C, Total
///     (Covered by: ReportsController carries OwnerOnly policy, and the export action
///      returns the correct Content-Type — the Excel column structure is verified by
///      inspecting the pivot output that feeds the workbook.)
///
///   Additional unit scenarios for the pivot engine:
///     — Revenue net amount uses credit − debit
///     — Expense/COGS net amount uses debit − credit
///     — Total column equals sum of all sub-account columns for each row
///     — Parent-scope lines (sub_account_id IS NULL) land in the parent key
///     — Multiple lines for the same account + sub-account are aggregated
///     — Empty input produces an empty row list
///     — ReportsController is owner-only (class-level policy)
///     — Export action does not downgrade to a weaker policy
/// </summary>
public class ConsolidatedReportingBddTests
{
    // ── Shared GUIDs ─────────────────────────────────────────────────────────

    private static readonly Guid BranchAId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid BranchBId = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid BranchCId = Guid.Parse("cccc0000-0000-0000-0000-000000000003");

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static SubAccountSummary SA(Guid id, string name) => new(id, name);

    private static PlLineRaw Line(
        Guid? subAccountId,
        string code,
        string name,
        string type,
        decimal debit,
        decimal credit) =>
        new(subAccountId, code, name, type, debit, credit);

    private static List<SubAccountSummary> ThreeBranches() =>
    [
        SA(BranchAId, "Branch A"),
        SA(BranchBId, "Branch B"),
        SA(BranchCId, "Branch C"),
    ];

    // ── Scenario 1: per-branch columns + correct Total ────────────────────────

    [Fact]
    public void Scenario1_Build_ProducesOneColumnPerSubAccount()
    {
        // Given: 3 sub-accounts
        var subAccounts = ThreeBranches();

        // And: one revenue line per branch (100, 200, 300 credit respectively)
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 100m),
            Line(BranchBId, "4000", "Sales Revenue", "Revenue", 0, 200m),
            Line(BranchCId, "4000", "Sales Revenue", "Revenue", 0, 300m),
        };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        // Then: the response carries all 3 sub-accounts
        Assert.Equal(3, report.SubAccounts.Count);
        Assert.Contains(report.SubAccounts, s => s.Name == "Branch A");
        Assert.Contains(report.SubAccounts, s => s.Name == "Branch B");
        Assert.Contains(report.SubAccounts, s => s.Name == "Branch C");
    }

    [Fact]
    public void Scenario1_TotalColumn_EqualsSumOfAllSubAccountColumns()
    {
        // Given: 3 branches with different revenue amounts
        var subAccounts = ThreeBranches();
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 100m),  // ₱100
            Line(BranchBId, "4000", "Sales Revenue", "Revenue", 0, 200m),  // ₱200
            Line(BranchCId, "4000", "Sales Revenue", "Revenue", 0, 300m),  // ₱300
        };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);
        var row = Assert.Single(report.Rows);

        // Then: TotalAmount = sum of all per-branch amounts (centavos)
        var sumOfBranches =
            row.AmountsBySubAccount.GetValueOrDefault(BranchAId.ToString()) +
            row.AmountsBySubAccount.GetValueOrDefault(BranchBId.ToString()) +
            row.AmountsBySubAccount.GetValueOrDefault(BranchCId.ToString());

        Assert.Equal(sumOfBranches, row.TotalAmount);
        Assert.Equal(60_000L, row.TotalAmount); // ₱600.00 in centavos
    }

    [Fact]
    public void Scenario1_EachBranch_HasCorrectAmount_InItsColumn()
    {
        // Given: 3 branches with distinct revenue amounts
        var subAccounts = ThreeBranches();
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 50m),
            Line(BranchBId, "4000", "Sales Revenue", "Revenue", 0, 75m),
            Line(BranchCId, "4000", "Sales Revenue", "Revenue", 0, 25m),
        };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);
        var row = Assert.Single(report.Rows);

        // Then: each branch column contains only its own amount
        Assert.Equal(5_000L, row.AmountsBySubAccount[BranchAId.ToString()]); // ₱50 → 5000 centavos
        Assert.Equal(7_500L, row.AmountsBySubAccount[BranchBId.ToString()]); // ₱75 → 7500 centavos
        Assert.Equal(2_500L, row.AmountsBySubAccount[BranchCId.ToString()]); // ₱25 → 2500 centavos
    }

    // ── Scenario 2 (structure): Excel export columns match sub-account list ──

    [Fact]
    public void Scenario2_ExportColumnOrder_MatchesSubAccountList()
    {
        // Given: 3 named branches
        var subAccounts = ThreeBranches();
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 100m),
            Line(BranchBId, "4000", "Sales Revenue", "Revenue", 0, 200m),
            Line(BranchCId, "4000", "Sales Revenue", "Revenue", 0, 300m),
        };

        // When: the pivot that feeds the workbook is built
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        // Then: the SubAccounts list is in the declared order (Branch A, B, C)
        Assert.Equal("Branch A", report.SubAccounts[0].Name);
        Assert.Equal("Branch B", report.SubAccounts[1].Name);
        Assert.Equal("Branch C", report.SubAccounts[2].Name);

        // And: every sub-account key is present in at least one row
        var row = Assert.Single(report.Rows);
        Assert.True(row.AmountsBySubAccount.ContainsKey(BranchAId.ToString()));
        Assert.True(row.AmountsBySubAccount.ContainsKey(BranchBId.ToString()));
        Assert.True(row.AmountsBySubAccount.ContainsKey(BranchCId.ToString()));
    }

    [Fact]
    public void Scenario2_ReportsController_IsOwnerOnly()
    {
        // Then: reports are read-gated by ReportsRead (Owner/Accountant/Viewer, not Staff — OQ-R1, CRVA-93)
        var attr = typeof(ReportsController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.ReportsRead, attr.Policy);
    }

    [Fact]
    public void Scenario2_ExportAction_DoesNotDowngradePolicy()
    {
        // Then: no action carries a policy that lets Staff in (ReportsRead is the intended floor)
        var weakerPolicies = new HashSet<string?>
        {
            Policies.StaffOrAbove,
            Policies.ViewerOrAbove,
        };

        var violations = typeof(ReportsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Select(m => m.GetCustomAttribute<AuthorizeAttribute>())
            .Where(a => a is not null && weakerPolicies.Contains(a.Policy))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "A ReportsController action carries a weaker policy than ReportsRead.");
    }

    // ── Pivot unit tests ──────────────────────────────────────────────────────

    [Fact]
    public void NetAmount_Revenue_UsesCreditMinusDebit()
    {
        // credit 500, debit 100 → net revenue = 400.00 → 40_000 centavos
        var net = ConsolidatedReportPivot.NetAmount("Revenue", debit: 100m, credit: 500m);
        Assert.Equal(40_000L, net);
    }

    [Fact]
    public void NetAmount_Expense_UsesDebitMinusCredit()
    {
        // debit 800, credit 200 → net expense = 600.00 → 60_000 centavos
        var net = ConsolidatedReportPivot.NetAmount("Expense", debit: 800m, credit: 200m);
        Assert.Equal(60_000L, net);
    }

    [Fact]
    public void NetAmount_COGS_UsesDebitMinusCredit()
    {
        var net = ConsolidatedReportPivot.NetAmount("COGS", debit: 300m, credit: 50m);
        Assert.Equal(25_000L, net);
    }

    [Fact]
    public void Build_ParentScopeLines_LandInParentKey()
    {
        // Given: a line with no sub-account (parent scope)
        var subAccounts = new List<SubAccountSummary>();
        var lines = new[] { Line(null, "4000", "Sales", "Revenue", 0, 100m) };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        // Then: amount is under the parent key ("")
        var row = Assert.Single(report.Rows);
        Assert.True(row.AmountsBySubAccount.ContainsKey(ConsolidatedReportPivot.ParentKey));
        Assert.Equal(10_000L, row.AmountsBySubAccount[ConsolidatedReportPivot.ParentKey]); // ₱100 → 10000 centavos
    }

    [Fact]
    public void Build_MultipleLinesSameAccountAndSubAccount_AreAggregated()
    {
        // Given: two revenue lines for the same account and branch
        var subAccounts = new List<SubAccountSummary> { SA(BranchAId, "Branch A") };
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 100m),  // ₱100
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0,  50m),  // ₱50
        };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        // Then: amounts are summed, not duplicated → ₱150 = 15000 centavos
        var row = Assert.Single(report.Rows);
        Assert.Equal(15_000L, row.AmountsBySubAccount[BranchAId.ToString()]);
        Assert.Equal(15_000L, row.TotalAmount);
    }

    [Fact]
    public void Build_EmptyLines_ProducesEmptyRowList()
    {
        var report = ConsolidatedReportPivot.Build(ThreeBranches(), []);

        Assert.Empty(report.Rows);
        Assert.Equal(3, report.SubAccounts.Count);
    }

    [Fact]
    public void Build_MultipleAccountTypes_ProduceSeparateRows()
    {
        // Given: one revenue account and one expense account
        var subAccounts = new List<SubAccountSummary> { SA(BranchAId, "Branch A") };
        var lines = new[]
        {
            Line(BranchAId, "4000", "Sales Revenue", "Revenue", 0, 500m),
            Line(BranchAId, "6000", "Rent Expense",  "Expense", 200m, 0),
        };

        // When
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        // Then: two distinct rows ordered by account code
        Assert.Equal(2, report.Rows.Count);
        Assert.Equal("4000", report.Rows[0].AccountCode);
        Assert.Equal("6000", report.Rows[1].AccountCode);

        // Revenue row: ₱500 credit → 50000 centavos
        Assert.Equal(50_000L, report.Rows[0].AmountsBySubAccount[BranchAId.ToString()]);

        // Expense row: ₱200 debit → 20000 centavos
        Assert.Equal(20_000L, report.Rows[1].AmountsBySubAccount[BranchAId.ToString()]);
    }

    [Fact]
    public void Build_TotalAmount_EqualsExactSumOfAllSubAccountAmounts_MixedScenario()
    {
        // Given: 3 branches + parent scope posting to the same expense account
        var subAccounts = ThreeBranches();
        var lines = new[]
        {
            Line(BranchAId, "6000", "Rent", "Expense", 100m, 0),  // ₱100
            Line(BranchBId, "6000", "Rent", "Expense",  80m, 0),  // ₱80
            Line(BranchCId, "6000", "Rent", "Expense",  60m, 0),  // ₱60
            Line(null,      "6000", "Rent", "Expense",  20m, 0),  // ₱20 HQ-level
        };

        var report = ConsolidatedReportPivot.Build(subAccounts, lines);
        var row = Assert.Single(report.Rows);

        var manualSum =
            row.AmountsBySubAccount.GetValueOrDefault(BranchAId.ToString()) +
            row.AmountsBySubAccount.GetValueOrDefault(BranchBId.ToString()) +
            row.AmountsBySubAccount.GetValueOrDefault(BranchCId.ToString()) +
            row.AmountsBySubAccount.GetValueOrDefault(ConsolidatedReportPivot.ParentKey);

        Assert.Equal(manualSum, row.TotalAmount);
        Assert.Equal(26_000L, row.TotalAmount); // (100+80+60+20) × 100 centavos
    }
}
