using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Dual-Currency Reporting (CRVA-85)
///
///   Scenario: P&amp;L shows foreign-currency rows with PHP equivalent
///     Given transactions in PHP and USD
///     When I generate the P&amp;L
///     Then each foreign row shows: USD Amount, PHP Equivalent, Rate Used
/// </summary>
public class DualCurrencyReportingBddTests
{
    [Fact]
    public void ForeignRow_ShowsOriginalAmount_PhpEquivalent_AndRateUsed()
    {
        // Given: USD 1,000 of service revenue booked at ₱56 (credit side, in pesos)
        var lines = new[]
        {
            new PlForeignLineRaw("4010", "Service Revenue", "Revenue", "USD",
                TotalDebit: 0m, TotalCredit: 56_000m, OriginalDebit: 0m, OriginalCredit: 1_000m),
        };

        var rows = ConsolidatedReportPivot.BuildForeignDetails(lines);

        var row = Assert.Single(rows);
        Assert.Equal("USD", row.Currency);
        Assert.Equal(1_000_00L, row.OriginalAmountCentavos);
        Assert.Equal(56_000_00L, row.PhpEquivalentCentavos);
        Assert.Equal(56m, row.FxRateUsed);
    }

    [Fact]
    public void MultipleInvoicesAtDifferentRates_UseWeightedAverageRate()
    {
        // $1,000 at ₱56 and $1,000 at ₱58 → $2,000 = ₱114,000 → ₱57.00 average
        var lines = new[]
        {
            new PlForeignLineRaw("4010", "Service Revenue", "Revenue", "USD", 0m, 56_000m, 0m, 1_000m),
            new PlForeignLineRaw("4010", "Service Revenue", "Revenue", "USD", 0m, 58_000m, 0m, 1_000m),
        };

        var row = Assert.Single(ConsolidatedReportPivot.BuildForeignDetails(lines));

        Assert.Equal(2_000_00L, row.OriginalAmountCentavos);
        Assert.Equal(114_000_00L, row.PhpEquivalentCentavos);
        Assert.Equal(57m, row.FxRateUsed);
    }

    [Fact]
    public void SeparateCurrencies_GetSeparateRows()
    {
        var lines = new[]
        {
            new PlForeignLineRaw("4010", "Service Revenue", "Revenue", "USD", 0m, 56_000m, 0m, 1_000m),
            new PlForeignLineRaw("4010", "Service Revenue", "Revenue", "EUR", 0m, 62_000m, 0m, 1_000m),
        };

        var rows = ConsolidatedReportPivot.BuildForeignDetails(lines);

        Assert.Equal(["EUR", "USD"], rows.Select(r => r.Currency).ToArray());
    }
}
