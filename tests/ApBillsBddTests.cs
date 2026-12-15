using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Models;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Bills;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-99 Vendor Bills + AP Aging — pure rules (DB-backed paths are covered by the skippable integration suite).</summary>
public class ApBillsBddTests
{
    private static readonly DateOnly Today = new(2026, 7, 1);

    // ── TC-106-1 bucket boundaries (AC-106-1) ─────────────────────────────────

    [Theory]
    [InlineData(0, "current")] [InlineData(30, "current")] [InlineData(31, "31-60")] [InlineData(60, "31-60")]
    [InlineData(61, "61-90")] [InlineData(90, "61-90")] [InlineData(91, "90+")]
    public void Aging_buckets_use_ar_semantics(int days, string bucket) => Assert.Equal(bucket, ArAgingBuckets.Classify(days));

    [Fact]
    public void Bill_due_in_45_days_is_current_and_60_days_past_due_is_31_60()
    {
        var future = new ApAgingRow { VendorId = Guid.NewGuid(), VendorName = "V", BillId = Guid.NewGuid(), DaysOverdue = 0, OutstandingPhpCentavos = 1_000_000 };
        var late = new ApAgingRow { VendorId = future.VendorId, VendorName = "V", BillId = Guid.NewGuid(), DaysOverdue = 60, OutstandingPhpCentavos = 500_000 };
        var r = ApAgingBuilder.Build([future, late], Today, null);
        Assert.Equal(1_000_000, r.Totals.CurrentCentavos);
        Assert.Equal(500_000, r.Totals.Days31_60Centavos);
        Assert.Equal(1_500_000, r.Totals.TotalCentavos);
        Assert.Equal(r.Totals.TotalCentavos, r.Vendors.Sum(v => v.TotalCentavos));
    }

    // ── TC-106-2 posting is balanced (AC-106-2) ───────────────────────────────

    [Fact]
    public void Bill_posting_debits_expenses_and_credits_AP_for_the_same_total()
    {
        var ap = Guid.NewGuid(); var rent = Guid.NewGuid(); var supplies = Guid.NewGuid();
        var lines = BillRules.BuildBillLines(ap, [(rent, 6000m), (supplies, 4000m), (rent, 0.01m)], 1m, "Bill 1");
        Assert.Equal(lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount));
        Assert.Equal(1_000_001, lines.Single(l => l.AccountId == ap).CreditAmount);
        Assert.Equal(2, lines.Count(l => l.DebitAmount > 0));
    }

    [Fact]
    public void Foreign_bill_is_posted_in_php_and_still_balances_after_rounding()
    {
        var ap = Guid.NewGuid();
        var lines = BillRules.BuildBillLines(ap, [(Guid.NewGuid(), 33.33m), (Guid.NewGuid(), 33.33m), (Guid.NewGuid(), 33.34m)], 56.789m, "FX");
        Assert.Equal(lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount));
    }

    // ── TC-106-3 payments (AC-106-3) ──────────────────────────────────────────

    [Fact]
    public void Partial_payment_reduces_outstanding_and_sets_partially_paid()
    {
        Assert.Null(BillRules.ValidatePayment("open", 10_000m, 4_000m, Today, Today));
        Assert.Equal("partially_paid", BillRules.StatusAfterPayment(10_000m, 4_000m));
        Assert.Equal("paid", BillRules.StatusAfterPayment(10_000m, 10_000m));
        Assert.Equal("open", BillRules.StatusAfterPayment(10_000m, 0m));
        var lines = BillRules.BuildPaymentLines(Guid.NewGuid(), Guid.NewGuid(), 400_000, "pay");
        Assert.Equal(lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount));
    }

    [Theory]
    [InlineData("draft", 100, 10, "Only approved")]
    [InlineData("paid", 0, 10, "Only approved")]
    [InlineData("void", 100, 10, "Only approved")]
    [InlineData("open", 100, 0, "greater than zero")]
    [InlineData("open", 100, -5, "greater than zero")]
    [InlineData("open", 100, 100.01, "exceeds")]
    public void Invalid_payments_are_rejected(string status, double outstanding, double amount, string fragment) =>
        Assert.Contains(fragment, BillRules.ValidatePayment(status, (decimal)outstanding, (decimal)amount, Today, Today));

    [Fact]
    public void Payment_before_bill_date_is_rejected() =>
        Assert.NotNull(BillRules.ValidatePayment("open", 100m, 10m, Today.AddDays(-1), Today));

    [Fact]
    public void Paying_the_full_balance_settles_the_remaining_php_exactly()
    {
        // 3 payments of 33.33 at 56.789 would leave rounding residue; the final full settlement must clear it.
        const decimal fx = 56.789m;
        var total = BillRules.ToCentavos(100m, fx);
        long paid = 0; decimal paidAmt = 0;
        foreach (var amt in new[] { 33.33m, 33.33m })
        {
            paid += BillRules.PaymentPhpCentavos(amt, 100m - paidAmt, fx, total - paid); paidAmt += amt;
        }
        paid += BillRules.PaymentPhpCentavos(33.34m, 100m - paidAmt, fx, total - paid);
        Assert.Equal(total, paid);
    }

    // ── Validation ────────────────────────────────────────────────────────────

    [Fact]
    public void Bill_validation_rules()
    {
        var ok = new[] { new BillLineDraft("Rent", "5030", 100m) };
        Assert.Empty(BillRules.Validate("INV-1", Today, Today.AddDays(30), "PHP", 1m, ok));
        Assert.NotEmpty(BillRules.Validate("", Today, Today, "PHP", 1m, ok));
        Assert.NotEmpty(BillRules.Validate("A", Today, Today.AddDays(-1), "PHP", 1m, ok));
        Assert.NotEmpty(BillRules.Validate("A", Today, Today, "PHP", 1m, []));
        Assert.NotEmpty(BillRules.Validate("A", Today, Today, "PHP", 1m, [new BillLineDraft("x", "5030", 0m)]));
        Assert.NotEmpty(BillRules.Validate("A", Today, Today, "USD", 1m, ok));
        Assert.Empty(BillRules.Validate("A", Today, Today, "USD", 56.5m, ok));
    }

    [Fact]
    public void Overdue_is_derived_from_due_date_and_open_status()
    {
        Assert.True(BillRules.IsOverdue("open", Today.AddDays(-1), Today));
        Assert.True(BillRules.IsOverdue("partially_paid", Today.AddDays(-1), Today));
        Assert.False(BillRules.IsOverdue("paid", Today.AddDays(-30), Today));
        Assert.False(BillRules.IsOverdue("void", Today.AddDays(-30), Today));
        Assert.False(BillRules.IsOverdue("open", Today, Today));
    }

    // ── TC-106-6 AP report == control account (property test) ─────────────────

    [Fact]
    public void Random_bill_and_payment_sequences_keep_aging_total_equal_to_the_AP_control_balance()
    {
        var rng = new Random(106);
        for (var run = 0; run < 100; run++)
        {
            var apAccount = Guid.NewGuid();
            long apControl = 0; // credits − debits on 2010
            var rows = new List<ApAgingRow>();

            for (var b = 0; b < rng.Next(1, 8); b++)
            {
                var fx = rng.Next(0, 3) == 0 ? 1m : Math.Round((decimal)(40 + rng.NextDouble() * 30), 4);
                var lineCount = rng.Next(1, 4);
                var lines = Enumerable.Range(0, lineCount).Select(_ => (Guid.NewGuid(), Math.Round((decimal)(rng.NextDouble() * 5000 + 1), 2))).ToList();
                var total = lines.Sum(l => l.Item2);
                var posted = BillRules.BuildBillLines(apAccount, lines, fx, "b");
                Assert.Equal(posted.Sum(l => l.DebitAmount), posted.Sum(l => l.CreditAmount));
                var totalPhp = posted.Single(l => l.AccountId == apAccount).CreditAmount;
                apControl += totalPhp;

                decimal paid = 0; long paidPhp = 0; var voided = rng.Next(0, 6) == 0;
                if (!voided)
                {
                    for (var p = 0; p < rng.Next(0, 4); p++)
                    {
                        var outstanding = total - paid;
                        if (outstanding <= 0) break;
                        var amt = rng.Next(0, 3) == 0 ? outstanding : Math.Round(outstanding * (decimal)rng.NextDouble(), 2);
                        if (amt <= 0) continue;
                        var php = BillRules.PaymentPhpCentavos(amt, outstanding, fx, totalPhp - paidPhp);
                        apControl -= php; paid += amt; paidPhp += php;
                    }
                }
                else apControl -= totalPhp; // void reverses the whole bill

                if (!voided && paid < total)
                    rows.Add(new ApAgingRow { BillId = Guid.NewGuid(), VendorId = Guid.NewGuid(), VendorName = "v", DaysOverdue = rng.Next(0, 200), OutstandingPhpCentavos = totalPhp - paidPhp });
            }

            var report = ApAgingBuilder.Build(rows, Today, apControl);
            Assert.Equal(0, report.ReconciliationDifferenceCentavos);
        }
    }

    // ── TC-106-7 role matrix ──────────────────────────────────────────────────

    private static string? PolicyOf(Type t, string method) =>
        t.GetMethod(method)!.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().FirstOrDefault()?.Policy;

    [Fact]
    public void Staff_can_draft_but_only_accountants_approve_void_and_pay()
    {
        Assert.Equal(Policies.StaffOrAbove, PolicyOf(typeof(BillsController), nameof(BillsController.Create)));
        Assert.Equal(Policies.StaffOrAbove, PolicyOf(typeof(BillsController), nameof(BillsController.Update)));
        foreach (var m in new[] { nameof(BillsController.Approve), nameof(BillsController.Void), nameof(BillsController.Pay), nameof(BillsController.VoidPayment) })
            Assert.Equal(Policies.AccountantOrAbove, PolicyOf(typeof(BillsController), m));
        Assert.Equal(Policies.ViewerOrAbove, typeof(BillsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal(Policies.ReportsRead, typeof(ApAgingController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal(Policies.AccountantOrAbove, PolicyOf(typeof(VendorsController), nameof(VendorsController.Delete)));
    }

    [Fact]
    public void Payment_endpoint_is_idempotent()
    {
        Assert.Contains(typeof(BillsController).GetMethod(nameof(BillsController.Pay))!.GetCustomAttributes(true), a => a is IdempotentAttribute);
    }
}
