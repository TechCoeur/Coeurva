using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: AR and AP Tracking
///
///   Scenario: AR aging buckets displayed correctly
///     Given invoices with various due dates
///     When I navigate to Accounting > Accounts Receivable
///     Then invoices are grouped into: Current (0–30d), 31–60d, 61–90d, 90+
///     And each bucket shows total outstanding in PHP
///
///   Scenario: Dashboard Outstanding total matches AR report
///     Given AR aging shows ₱50,000 total outstanding
///     When I view the Dashboard
///     Then the Outstanding card also shows ₱50,000
/// </summary>
public class ArAgingBddTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ArAgingItem Item(string bucket, long phpCentavos, int daysOverdue = 0) =>
        new(
            InvoiceId:            Guid.NewGuid(),
            InvoiceNumber:        "INV-TEST",
            ClientName:           "Test Client",
            IssuedDate:           DateTimeOffset.UtcNow.AddDays(-30),
            DueDate:              DateTimeOffset.UtcNow.AddDays(-daysOverdue),
            Currency:             "PHP",
            Amount:               phpCentavos / 100m,
            PhpEquivalentCentavos: phpCentavos,
            DaysOverdue:          daysOverdue,
            Bucket:               bucket);

    // ── Scenario: AR aging buckets — Classify() ───────────────────────────────

    [Theory]
    [InlineData(0,  ArAgingBuckets.Current)]   // Not yet due (due today)
    [InlineData(1,  ArAgingBuckets.Current)]   // 1 day overdue → still Current (0–30d)
    [InlineData(15, ArAgingBuckets.Current)]   // 15 days overdue → Current (0–30d)
    [InlineData(30, ArAgingBuckets.Current)]   // Boundary: 30 days → still Current
    public void Classify_CurrentBucket(int daysOverdue, string expected) =>
        Assert.Equal(expected, ArAgingBuckets.Classify(daysOverdue));

    [Theory]
    [InlineData(31, ArAgingBuckets.Days31_60)]  // Boundary: 31 days → 31-60
    [InlineData(45, ArAgingBuckets.Days31_60)]
    [InlineData(60, ArAgingBuckets.Days31_60)]  // Boundary: 60 days → still 31-60
    public void Classify_31_60Bucket(int daysOverdue, string expected) =>
        Assert.Equal(expected, ArAgingBuckets.Classify(daysOverdue));

    [Theory]
    [InlineData(61, ArAgingBuckets.Days61_90)]  // Boundary: 61 days → 61-90
    [InlineData(75, ArAgingBuckets.Days61_90)]
    [InlineData(90, ArAgingBuckets.Days61_90)]  // Boundary: 90 days → still 61-90
    public void Classify_61_90Bucket(int daysOverdue, string expected) =>
        Assert.Equal(expected, ArAgingBuckets.Classify(daysOverdue));

    [Theory]
    [InlineData(91,  ArAgingBuckets.Days90Plus)]  // Boundary: 91 days → 90+
    [InlineData(120, ArAgingBuckets.Days90Plus)]
    [InlineData(365, ArAgingBuckets.Days90Plus)]
    public void Classify_90PlusBucket(int daysOverdue, string expected) =>
        Assert.Equal(expected, ArAgingBuckets.Classify(daysOverdue));

    // ── Scenario: AR aging buckets — ComputeSummary() ─────────────────────────

    [Fact]
    public void ComputeSummary_Scenario1_GroupsInvoicesIntoCorrectBuckets()
    {
        // Given: invoices spanning all four aging buckets
        var items = new List<ArAgingItem>
        {
            Item(ArAgingBuckets.Current,    2_000_000, daysOverdue:  0),  // ₱20,000 current
            Item(ArAgingBuckets.Current,    1_500_000, daysOverdue: 15),  // ₱15,000 early overdue
            Item(ArAgingBuckets.Days31_60,  1_000_000, daysOverdue: 45),  // ₱10,000
            Item(ArAgingBuckets.Days61_90,    500_000, daysOverdue: 75),  // ₱5,000
            Item(ArAgingBuckets.Days90Plus,   300_000, daysOverdue: 120), // ₱3,000
        };

        // When
        var summary = ArAgingBuckets.ComputeSummary(items);

        // Then: each bucket shows its correct PHP total in centavos
        Assert.Equal(3_500_000L, summary.CurrentCentavos);     // ₱35,000 (current + 0–30d overdue)
        Assert.Equal(1_000_000L, summary.Days31_60Centavos);   // ₱10,000
        Assert.Equal(  500_000L, summary.Days61_90Centavos);   // ₱5,000
        Assert.Equal(  300_000L, summary.Days90PlusCentavos);  // ₱3,000
    }

    [Fact]
    public void ComputeSummary_TotalOutstanding_EqualsSumOfAllBuckets()
    {
        // Given
        var items = new List<ArAgingItem>
        {
            Item(ArAgingBuckets.Current,    2_000_000),
            Item(ArAgingBuckets.Days31_60,  1_000_000),
            Item(ArAgingBuckets.Days61_90,    500_000),
            Item(ArAgingBuckets.Days90Plus,   300_000),
        };

        // When
        var summary = ArAgingBuckets.ComputeSummary(items);

        var total = summary.CurrentCentavos
                  + summary.Days31_60Centavos
                  + summary.Days61_90Centavos
                  + summary.Days90PlusCentavos;

        // Then: grand total equals ₱38,000
        Assert.Equal(3_800_000L, total);
    }

    [Fact]
    public void ComputeSummary_EmptyList_ReturnsZeroSummary()
    {
        var summary = ArAgingBuckets.ComputeSummary([]);

        Assert.Equal(0L, summary.CurrentCentavos);
        Assert.Equal(0L, summary.Days31_60Centavos);
        Assert.Equal(0L, summary.Days61_90Centavos);
        Assert.Equal(0L, summary.Days90PlusCentavos);
    }

    [Fact]
    public void ComputeSummary_MultipleItemsInSameBucket_AreAggregated()
    {
        // Given: two invoices both in the 31-60 bucket
        var items = new List<ArAgingItem>
        {
            Item(ArAgingBuckets.Days31_60, 1_000_000, daysOverdue: 35),
            Item(ArAgingBuckets.Days31_60,   500_000, daysOverdue: 50),
        };

        var summary = ArAgingBuckets.ComputeSummary(items);

        Assert.Equal(1_500_000L, summary.Days31_60Centavos);
        Assert.Equal(0L,         summary.CurrentCentavos);
    }

    // ── Scenario: Dashboard Outstanding total matches AR report ───────────────

    [Fact]
    public void Scenario2_ArAgingTotal_MatchesDashboardOutstanding()
    {
        // Given: AR aging shows ₱50,000 total outstanding (5,000,000 centavos)
        var items = new List<ArAgingItem>
        {
            Item(ArAgingBuckets.Current,    2_000_000),  // ₱20,000
            Item(ArAgingBuckets.Days31_60,  1_500_000),  // ₱15,000
            Item(ArAgingBuckets.Days61_90,  1_000_000),  // ₱10,000
            Item(ArAgingBuckets.Days90Plus,   500_000),  // ₱5,000
        };

        var arSummary = ArAgingBuckets.ComputeSummary(items);
        var arTotal = arSummary.CurrentCentavos
                    + arSummary.Days31_60Centavos
                    + arSummary.Days61_90Centavos
                    + arSummary.Days90PlusCentavos;

        // The Dashboard outstanding card is sourced from the same invoices table
        // (status IN ('sent','viewed','overdue')), so its centavos value must match.
        // Simulated here by summing the same items that would feed the AR aging query.
        var dashboardOutstandingCentavos = items.Sum(i => i.PhpEquivalentCentavos);

        Assert.Equal(5_000_000L, arTotal);
        Assert.Equal(dashboardOutstandingCentavos, arTotal);
    }

    // ── Authorization ─────────────────────────────────────────────────────────

    [Fact]
    public void ReportsController_IsReportsRead_ArAgingEndpointsInheritPolicy()
    {
        // ReportsController carries [Authorize(Policy = Policies.ReportsRead)] at the class level (CRVA-93, OQ-R1).
        // All AR aging endpoints inherit this — no weaker per-action override must exist.
        var classAttr = typeof(ReportsController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(classAttr);
        Assert.Equal(Policies.ReportsRead, classAttr.Policy);
    }

    [Fact]
    public void ArAgingEndpoints_DoNotDowngradePolicy()
    {
        var weakerPolicies = new HashSet<string?>
        {
            Policies.AccountantOrAbove,
            Policies.StaffOrAbove,
            Policies.ViewerOrAbove,
        };

        var arAgingMethods = typeof(ReportsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(m => m.Name.StartsWith("GetArAging")
                     || m.Name.StartsWith("ExportArAging")
                     || m.Name.StartsWith("SendReminders"));

        foreach (var method in arAgingMethods)
        {
            var methodAttr = method.GetCustomAttribute<AuthorizeAttribute>();
            // No per-action override is fine (inherits class-level OwnerOnly)
            // but a weaker override must never exist
            if (methodAttr is not null)
                Assert.False(weakerPolicies.Contains(methodAttr.Policy),
                    $"{method.Name} has a weaker policy than OwnerOnly");
        }
    }

    // ── Bucket boundary edge cases ────────────────────────────────────────────

    [Fact]
    public void Classify_Boundary30_IsStillCurrent()
    {
        // The Current (0–30d) bucket is inclusive of day 30
        Assert.Equal(ArAgingBuckets.Current, ArAgingBuckets.Classify(30));
    }

    [Fact]
    public void Classify_Boundary31_EntersNext31_60Bucket()
    {
        Assert.Equal(ArAgingBuckets.Days31_60, ArAgingBuckets.Classify(31));
    }

    [Fact]
    public void Classify_Boundary60_IsStill31_60()
    {
        Assert.Equal(ArAgingBuckets.Days31_60, ArAgingBuckets.Classify(60));
    }

    [Fact]
    public void Classify_Boundary61_Enters61_90Bucket()
    {
        Assert.Equal(ArAgingBuckets.Days61_90, ArAgingBuckets.Classify(61));
    }

    [Fact]
    public void Classify_Boundary90_IsStill61_90()
    {
        Assert.Equal(ArAgingBuckets.Days61_90, ArAgingBuckets.Classify(90));
    }

    [Fact]
    public void Classify_Boundary91_Enters90PlusBucket()
    {
        Assert.Equal(ArAgingBuckets.Days90Plus, ArAgingBuckets.Classify(91));
    }
}
