using Coeurva.Api.DTOs.Reports;

namespace Coeurva.Api.Services;

/// <summary>
/// Pure static helpers for AR aging bucket classification.
/// Extracted as a static class so unit tests can exercise the logic
/// without spinning up a controller or database.
/// </summary>
public static class ArAgingBuckets
{
    public const string Current = "current";
    public const string Days31_60 = "31-60";
    public const string Days61_90 = "61-90";
    public const string Days90Plus = "90+";

    /// <summary>
    /// Classifies an invoice into one of four aging buckets.
    /// daysOverdue is computed as MAX(0, asOfDate - dueDate).
    /// A value of 0 means the invoice is current (not yet due or due today).
    /// </summary>
    public static string Classify(int daysOverdue) => daysOverdue switch
    {
        <= 30  => Current,
        <= 60  => Days31_60,
        <= 90  => Days61_90,
        _      => Days90Plus,
    };

    public static ArAgingBucketSummary ComputeSummary(IEnumerable<ArAgingItem> items)
    {
        long current = 0, d3160 = 0, d6190 = 0, d90plus = 0;
        foreach (var item in items)
        {
            switch (item.Bucket)
            {
                case Current:    current += item.PhpEquivalentCentavos; break;
                case Days31_60:  d3160   += item.PhpEquivalentCentavos; break;
                case Days61_90:  d6190   += item.PhpEquivalentCentavos; break;
                case Days90Plus: d90plus += item.PhpEquivalentCentavos; break;
            }
        }
        return new ArAgingBucketSummary(current, d3160, d6190, d90plus);
    }
}
