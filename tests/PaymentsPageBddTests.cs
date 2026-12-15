using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Live Payments page (CRVA-94) — pure logic that needs no database.
/// </summary>
public class PaymentsPageBddTests
{
    private static PaymentSummaryInput G(string? method, decimal php, int count = 1, string? currency = "PHP", decimal? amount = null, DateTime? rateDate = null) =>
        new(method, currency, amount ?? php, php, count, rateDate);

    [Fact] // AC-107-1
    public void Mixed_methods_total_and_split_33_67()
    {
        var s = PaymentSummaryBuilder.Build([G("gcash", 5_000), G("bank_transfer", 10_000)], previousTotal: 0);

        Assert.Equal(15_000, s.Total);
        Assert.Equal(2, s.Count);
        var bank = s.ByMethod.Single(m => m.Method == "Bank transfer");
        var gcash = s.ByMethod.Single(m => m.Method == "GCash");
        Assert.Equal(66.7m, bank.SharePct);
        Assert.Equal(33.3m, gcash.SharePct);
        Assert.Equal("Bank transfer", s.ByMethod[0].Method); // largest first
    }

    [Theory]
    [InlineData(null, "Other")]
    [InlineData("", "Other")]
    [InlineData("crypto", "Other")]
    [InlineData("CASH", "Cash")]
    [InlineData("bank_transfer", "Bank transfer")]
    [InlineData("paymaya", "Maya")]
    [InlineData("check", "Cheque")]
    public void Unknown_methods_are_grouped_as_Other(string? raw, string expected) =>
        Assert.Equal(expected, PaymentMethodLabels.Normalize(raw));

    [Fact]
    public void Unknown_and_null_methods_merge_into_one_Other_bucket()
    {
        var s = PaymentSummaryBuilder.Build([G(null, 100), G("crypto", 300), G("cash", 600)], 0);

        var other = s.ByMethod.Single(m => m.Method == "Other");
        Assert.Equal(400, other.Amount);
        Assert.Equal(2, other.Count);
    }

    [Fact] // AC-107-2
    public void Empty_period_gives_zero_total_and_no_NaN()
    {
        var s = PaymentSummaryBuilder.Build([], 0);

        Assert.Equal(0, s.Total);
        Assert.Empty(s.ByMethod);
        Assert.Null(s.DeltaPct);
    }

    [Fact] // AC-107-3
    public void Foreign_payment_shows_foreign_amount_and_php_equivalent_with_rate()
    {
        var s = PaymentSummaryBuilder.Build(
            [G("bank_transfer", php: 5_600, currency: "USD", amount: 100, rateDate: new DateTime(2026, 3, 1))], 0);

        var usd = Assert.Single(s.ByCurrency);
        Assert.Equal(("USD", 100m, 5_600m, 56m), (usd.Currency, usd.ForeignAmount, usd.PhpAmount, usd.Rate));
        Assert.Equal(new DateTime(2026, 3, 1), usd.RateDate);
        Assert.Equal(5_600, s.FxReceivedPhp);
    }

    [Fact]
    public void PHP_payments_are_not_listed_as_foreign()
    {
        var s = PaymentSummaryBuilder.Build([G("cash", 1_000)], 0);
        Assert.Empty(s.ByCurrency);
        Assert.Equal(0, s.FxReceivedPhp);
    }

    [Fact]
    public void Previous_period_delta_percentage()
    {
        var s = PaymentSummaryBuilder.Build([G("cash", 12_000)], previousTotal: 10_000);
        Assert.Equal(20.0m, s.DeltaPct);
        Assert.Equal(10_000, s.PreviousTotal);
    }

    // ── Void rules ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("paid", false, "sent")]
    [InlineData("paid", true, "overdue")]
    [InlineData("sent", false, "sent")]
    [InlineData("overdue", true, "overdue")]
    public void Voiding_reopens_a_paid_invoice(string status, bool pastDue, string expected)
    {
        var now = new DateTimeOffset(2026, 3, 15, 0, 0, 0, TimeSpan.Zero);
        var due = pastDue ? now.AddDays(-5) : now.AddDays(5);
        Assert.Equal(expected, PaymentVoidRules.StatusAfterVoid(status, due, now));
    }

    // ── CSV export ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("@evil", "'@evil")]
    [InlineData(null, "")]
    public void Csv_cells_are_quoted_and_formula_injection_is_neutralised(string? input, string expected) =>
        Assert.Equal(expected, PaymentCsv.Cell(input));

    [Fact]
    public void Csv_has_header_and_one_line_per_payment()
    {
        var csv = PaymentCsv.Build([new PaymentListRow
        {
            PaidAt = new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero), Amount = 5_000, PhpAmount = 5_000,
            Method = "gcash", ClientName = "Lim, Enterprises", InvoiceNumber = "INV-1",
        }]).TrimEnd().Split('\n');

        Assert.Equal(2, csv.Length);
        Assert.StartsWith("Date,Invoice,Client", csv[0]);
        Assert.Contains("\"Lim, Enterprises\"", csv[1]);
        Assert.Contains("GCash", csv[1]);
    }

    // ── Role matrix (OQ-107-3) ────────────────────────────────────────────────

    private static string? PolicyOf(string method) =>
        typeof(PaymentsController).GetMethod(method)!.GetCustomAttribute<AuthorizeAttribute>()?.Policy;

    [Fact]
    public void Viewer_can_read_but_mutations_need_a_higher_role()
    {
        Assert.Equal(Policies.ViewerOrAbove, typeof(PaymentsController).GetCustomAttribute<AuthorizeAttribute>()!.Policy);
        Assert.Null(PolicyOf(nameof(PaymentsController.GetAll)));        // inherits ViewerOrAbove
        Assert.Null(PolicyOf(nameof(PaymentsController.GetSummary)));
        Assert.Null(PolicyOf(nameof(PaymentsController.Export)));

        Assert.Equal(Policies.StaffOrAbove, PolicyOf(nameof(PaymentsController.RecordOffline)));   // Staff may record
        Assert.Equal(Policies.AccountantOrAbove, PolicyOf(nameof(PaymentsController.Record)));
        Assert.Equal(Policies.AccountantOrAbove, PolicyOf(nameof(PaymentsController.SoftDelete))); // void = Accountant+
    }
}
