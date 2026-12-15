namespace Coeurva.Api.Services.Bills;

public sealed class ApAgingRow
{
    public Guid BillId { get; set; }
    public Guid VendorId { get; set; }
    public string VendorName { get; set; } = "";
    public string BillNumber { get; set; } = "";
    public DateTime BillDate { get; set; }
    public DateTime DueDate { get; set; }
    public string Currency { get; set; } = "PHP";
    public decimal Outstanding { get; set; }
    public long OutstandingPhpCentavos { get; set; }
    public int DaysOverdue { get; set; }
}

public sealed record ApAgingBill(Guid BillId, string BillNumber, DateTime BillDate, DateTime DueDate, string Currency, decimal Outstanding, long OutstandingPhpCentavos, int DaysOverdue, string Bucket);
public sealed record ApAgingVendor(Guid VendorId, string VendorName, long CurrentCentavos, long Days31_60Centavos, long Days61_90Centavos, long Days90PlusCentavos, long TotalCentavos, IReadOnlyList<ApAgingBill> Bills);
public sealed record ApAgingTotals(long CurrentCentavos, long Days31_60Centavos, long Days61_90Centavos, long Days90PlusCentavos, long TotalCentavos);
public sealed record ApAgingResponse(string AsOf, ApAgingTotals Totals, IReadOnlyList<ApAgingVendor> Vendors, long? ApControlBalanceCentavos, long? ReconciliationDifferenceCentavos);

/// <summary>Pure aging builder: same bucket semantics as AR aging (ArAgingBuckets), grouped by vendor.</summary>
public static class ApAgingBuilder
{
    public static ApAgingResponse Build(IEnumerable<ApAgingRow> rows, DateOnly asOf, long? apControlBalance)
    {
        var vendors = rows.GroupBy(r => (r.VendorId, r.VendorName)).Select(g =>
        {
            var bills = g.OrderBy(r => r.DueDate).Select(r => new ApAgingBill(
                r.BillId, r.BillNumber, r.BillDate, r.DueDate, r.Currency, r.Outstanding, r.OutstandingPhpCentavos, r.DaysOverdue,
                ArAgingBuckets.Classify(r.DaysOverdue))).ToList();
            long Sum(string bucket) => bills.Where(b => b.Bucket == bucket).Sum(b => b.OutstandingPhpCentavos);
            return new ApAgingVendor(g.Key.VendorId, g.Key.VendorName,
                Sum(ArAgingBuckets.Current), Sum(ArAgingBuckets.Days31_60), Sum(ArAgingBuckets.Days61_90), Sum(ArAgingBuckets.Days90Plus),
                bills.Sum(b => b.OutstandingPhpCentavos), bills);
        }).OrderByDescending(v => v.TotalCentavos).ToList();

        var totals = new ApAgingTotals(
            vendors.Sum(v => v.CurrentCentavos), vendors.Sum(v => v.Days31_60Centavos),
            vendors.Sum(v => v.Days61_90Centavos), vendors.Sum(v => v.Days90PlusCentavos), vendors.Sum(v => v.TotalCentavos));
        return new ApAgingResponse(asOf.ToString("yyyy-MM-dd"), totals, vendors, apControlBalance,
            apControlBalance is { } c ? totals.TotalCentavos - c : null);
    }
}
