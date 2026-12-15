using Coeurva.Api.DTOs.Reports;

namespace Coeurva.Api.Services;

/// <summary>
/// Pure P&amp;L statement builder (no I/O). Accrual basis: the lines come from posted journal entries.
/// Revenue natural balance = credit − debit; COGS and expense = debit − credit (see <see cref="ConsolidatedReportPivot.NetAmount"/>).
/// </summary>
public static class ProfitAndLossCalculator
{
    public static ProfitAndLossResponse Build(
        IEnumerable<PlLineRaw> current,
        IEnumerable<PlLineRaw> previous,
        DateTimeOffset from, DateTimeOffset to,
        DateTimeOffset compareFrom, DateTimeOffset compareTo,
        string currency,
        Guid? subAccountId = null)
    {
        var cur = Filter(current, subAccountId).ToList();
        var prev = Filter(previous, subAccountId).ToList();

        var curByAccount = Aggregate(cur);
        var prevByAccount = Aggregate(prev);

        var keys = curByAccount.Keys.Union(prevByAccount.Keys)
            .OrderBy(k => k.Code, StringComparer.Ordinal)
            .ToList();

        List<PlAccountRow> RowsFor(string type) => keys
            .Where(k => k.Type == type)
            .Select(k =>
            {
                var a = curByAccount.GetValueOrDefault(k);
                var p = prevByAccount.GetValueOrDefault(k);
                return new PlAccountRow(k.Code, k.Name, k.Type, a, p, a - p, Pct(a - p, p));
            })
            .ToList();

        var revenue = RowsFor("Revenue");
        var cogs = RowsFor("COGS");
        var expenses = RowsFor("Expense");

        PlTotal Total(long a, long p) => new(a, p, a - p, Pct(a - p, p));

        long rev = revenue.Sum(r => r.Amount), revP = revenue.Sum(r => r.PreviousAmount);
        long cg = cogs.Sum(r => r.Amount), cgP = cogs.Sum(r => r.PreviousAmount);
        long ex = expenses.Sum(r => r.Amount), exP = expenses.Sum(r => r.PreviousAmount);

        var gross = Total(rev - cg, revP - cgP);
        var net = Total(rev - cg - ex, revP - cgP - exP);

        // Ratios are null (rendered "—") when revenue is zero — never NaN/Infinity.
        var ratios = rev == 0
            ? new PlRatios(null, null, null)
            : new PlRatios(
                Math.Round((decimal)(rev - cg) / rev * 100, 1),
                Math.Round((decimal)(rev - cg - ex) / rev * 100, 1),
                Math.Round((decimal)ex / rev * 100, 1));

        return new ProfitAndLossResponse(
            from, to, compareFrom, compareTo, currency,
            revenue, cogs, expenses,
            Total(rev, revP), Total(cg, cgP), gross, Total(ex, exP), net,
            ratios,
            HasData: cur.Count > 0 && keys.Any(k => curByAccount.GetValueOrDefault(k) != 0));
    }

    /// <summary>Equal-length period immediately before [from, to].</summary>
    public static (DateTimeOffset From, DateTimeOffset To) PreviousPeriod(DateTimeOffset from, DateTimeOffset to)
    {
        var length = to - from;
        var prevTo = from.AddTicks(-1);
        return (prevTo - length, prevTo);
    }

    private static IEnumerable<PlLineRaw> Filter(IEnumerable<PlLineRaw> lines, Guid? subAccountId) =>
        subAccountId is { } id ? lines.Where(l => l.SubAccountId == id) : lines;

    private static Dictionary<(string Code, string Name, string Type), long> Aggregate(IEnumerable<PlLineRaw> lines) =>
        lines
            .GroupBy(l => (l.AccountCode, l.AccountName, l.AccountType))
            .ToDictionary(
                g => g.Key,
                g => g.Sum(l => ConsolidatedReportPivot.NetAmount(l.AccountType, l.TotalDebit, l.TotalCredit)));

    private static decimal? Pct(long delta, long previous) =>
        previous == 0 ? null : Math.Round((decimal)delta / Math.Abs(previous) * 100, 1);
}
