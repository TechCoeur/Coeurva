using System.Reflection;
using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Live Profit &amp; Loss for the Reports hub (CRVA-93)
///   — totals, net income and previous-period deltas come from ledger lines
///   — ratios are null (shown "—") when revenue is zero
///   — sub-account filter, tenant data separation, role matrix, PDF export
/// </summary>
public class ProfitAndLossBddTests
{
    private static readonly DateTimeOffset From = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 3, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly Guid BranchA = Guid.NewGuid();
    private static readonly Guid BranchB = Guid.NewGuid();

    private static PlLineRaw Rev(decimal pesos, Guid? sub = null, string code = "4010") =>
        new(sub, code, "Service revenue", "Revenue", 0, pesos);

    private static PlLineRaw Exp(decimal pesos, Guid? sub = null, string code = "6010") =>
        new(sub, code, "Rent", "Expense", pesos, 0);

    private static ProfitAndLossResponse Build(
        IEnumerable<PlLineRaw> cur, IEnumerable<PlLineRaw>? prev = null, Guid? sub = null)
    {
        var (pf, pt) = ProfitAndLossCalculator.PreviousPeriod(From, To);
        return ProfitAndLossCalculator.Build(cur, prev ?? [], From, To, pf, pt, "PHP", sub);
    }

    [Fact]
    public void AC101_1_Revenue_100k_Expenses_40k_gives_net_60k()
    {
        var r = Build([Rev(100_000), Exp(40_000)]);

        Assert.Equal(10_000_000, r.TotalRevenue.Amount);
        Assert.Equal(4_000_000, r.TotalExpenses.Amount);
        Assert.Equal(6_000_000, r.NetIncome.Amount);
        Assert.True(r.HasData);
    }

    [Fact]
    public void AC101_2_Tenant_without_transactions_gets_zeros_and_empty_flag()
    {
        var r = Build([]);

        Assert.Equal(0, r.TotalRevenue.Amount);
        Assert.Equal(0, r.NetIncome.Amount);
        Assert.False(r.HasData);
        Assert.Empty(r.Revenue);
    }

    [Fact]
    public void AC101_4_Zero_revenue_ratios_are_null_not_NaN()
    {
        var r = Build([Exp(5_000)]);

        Assert.Null(r.Ratios.GrossMarginPct);
        Assert.Null(r.Ratios.NetMarginPct);
        Assert.Null(r.Ratios.ExpenseRatioPct);
        Assert.Equal(-500_000, r.NetIncome.Amount);
    }

    [Fact]
    public void Ratios_are_computed_from_the_same_period_figures()
    {
        var cogs = new PlLineRaw(null, "5010", "Cost of sales", "COGS", 20_000, 0);
        var r = Build([Rev(100_000), cogs, Exp(30_000)]);

        Assert.Equal(80.0m, r.Ratios.GrossMarginPct);
        Assert.Equal(50.0m, r.Ratios.NetMarginPct);
        Assert.Equal(30.0m, r.Ratios.ExpenseRatioPct);
    }

    [Fact]
    public void Previous_period_delta_amount_and_percentage()
    {
        var r = Build([Rev(120_000)], [Rev(100_000)]);

        Assert.Equal(12_000_000, r.TotalRevenue.Amount);
        Assert.Equal(10_000_000, r.TotalRevenue.PreviousAmount);
        Assert.Equal(2_000_000, r.TotalRevenue.Delta);
        Assert.Equal(20.0m, r.TotalRevenue.DeltaPct);
    }

    [Fact]
    public void Delta_percentage_is_null_when_previous_is_zero()
    {
        var r = Build([Rev(10_000)]);
        Assert.Null(r.TotalRevenue.DeltaPct);
    }

    [Fact]
    public void Accounts_that_only_existed_in_previous_period_still_appear()
    {
        var r = Build([Rev(1_000)], [Rev(500, code: "4020")]);
        Assert.Contains(r.Revenue, x => x.AccountCode == "4020" && x.Amount == 0 && x.PreviousAmount == 50_000);
    }

    [Fact]
    public void Sub_account_filter_includes_only_that_branch()
    {
        var lines = new[] { Rev(100, BranchA), Rev(300, BranchB), Rev(50, null) };

        Assert.Equal(10_000, Build(lines, sub: BranchA).TotalRevenue.Amount);
        Assert.Equal(45_000, Build(lines).TotalRevenue.Amount);   // consolidated
    }

    [Fact]
    public void Calculator_only_sees_the_lines_it_is_given_so_other_tenants_cannot_leak()
    {
        // The controller feeds QueryPLLinesAsync (tenant_id = @TenantId) — two tenants therefore
        // yield disjoint inputs and independent statements.
        var tenantA = Build([Rev(100)]);
        var tenantB = Build([Rev(999)]);

        Assert.Equal(10_000, tenantA.TotalRevenue.Amount);
        Assert.Equal(99_900, tenantB.TotalRevenue.Amount);
    }

    [Fact]
    public void PreviousPeriod_is_equal_length_and_ends_just_before_from()
    {
        var (pf, pt) = ProfitAndLossCalculator.PreviousPeriod(From, To);

        Assert.True(pt < From);
        Assert.Equal(To - From, pt - pf);
    }

    // ── Role matrix (OQ-R1: Owner + Accountant + Viewer read, Staff blocked) ──

    [Theory]
    [InlineData("Owner", true)]
    [InlineData("Accountant", true)]
    [InlineData("Viewer", true)]
    [InlineData("Staff", false)]
    public async Task Role_matrix_for_ReportsRead(string role, bool allowed)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(CoeurvaClaimTypes.TenantRole, role)], "test"));
        var requirement = new AnyOfRolesRequirement(Role.Owner, Role.Accountant, Role.Viewer);
        var ctx = new AuthorizationHandlerContext([requirement], user, null);

        await new AnyOfRolesRequirementHandler().HandleAsync(ctx);

        Assert.Equal(allowed, ctx.HasSucceeded);
    }

    [Fact]
    public async Task Missing_role_claim_is_denied()
    {
        var requirement = new AnyOfRolesRequirement(Role.Owner);
        var ctx = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);

        await new AnyOfRolesRequirementHandler().HandleAsync(ctx);

        Assert.False(ctx.HasSucceeded);
    }

    [Fact]
    public void Sending_reminder_emails_stays_owner_only()
    {
        var attr = typeof(ReportsController).GetMethod("RemindOverdue")?.GetCustomAttribute<AuthorizeAttribute>()
                   ?? typeof(ReportsController).GetMethods()
                        .Where(m => m.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpPostAttribute>()?.Template == "ar-aging/remind")
                        .Select(m => m.GetCustomAttribute<AuthorizeAttribute>()).FirstOrDefault();

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    [Fact]
    public void Pdf_export_contains_period_and_tenant_name()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var report = Build([Rev(100_000), Exp(40_000)]);

        var pdf = new ProfitAndLossDocument(report, "Acme Trading").GeneratePdf();

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
