using Coeurva.Api.DTOs.Reports;

namespace Coeurva.Api.Services;

/// <summary>
/// Pure pivot logic for the consolidated P&L report — no I/O, fully testable.
/// </summary>
public static class ConsolidatedReportPivot
{
    public const string ParentKey = "";

    public static ConsolidatedPLResponse Build(
        List<SubAccountSummary> subAccounts,
        IEnumerable<PlLineRaw> lines)
    {
        var grouped = lines
            .GroupBy(l => new { l.AccountCode, l.AccountName, l.AccountType })
            .OrderBy(g => g.Key.AccountCode);

        var rows = new List<ConsolidatedReportRow>();
        foreach (var group in grouped)
        {
            var amountsBySubAccount = new Dictionary<string, long>();
            long total = 0;

            foreach (var line in group)
            {
                var net = NetAmount(group.Key.AccountType, line.TotalDebit, line.TotalCredit);
                var key = line.SubAccountId?.ToString() ?? ParentKey;
                amountsBySubAccount[key] = amountsBySubAccount.GetValueOrDefault(key) + net;
                total += net;
            }

            rows.Add(new ConsolidatedReportRow(
                group.Key.AccountCode,
                group.Key.AccountName,
                group.Key.AccountType,
                amountsBySubAccount,
                total));
        }

        return new ConsolidatedPLResponse(subAccounts, rows);
    }

    /// <summary>
    /// Folds invoice-linked journal lines into one dual-currency row per (account, currency):
    /// original amount, weighted-average rate (PHP ÷ original) and PHP equivalent.
    /// </summary>
    public static List<ForeignCurrencyDetail> BuildForeignDetails(IEnumerable<PlForeignLineRaw> lines) =>
        lines
            .GroupBy(l => new { l.AccountCode, l.AccountName, l.AccountType, l.Currency })
            .OrderBy(g => g.Key.AccountCode).ThenBy(g => g.Key.Currency)
            .Select(g =>
            {
                var php  = g.Sum(l => NetAmount(g.Key.AccountType, l.TotalDebit, l.TotalCredit));
                var orig = g.Sum(l => NetAmount(g.Key.AccountType, l.OriginalDebit, l.OriginalCredit));
                var rate = orig == 0 ? 0m : Math.Round((decimal)php / orig, 6);
                return new ForeignCurrencyDetail(
                    g.Key.AccountCode, g.Key.AccountName, g.Key.AccountType, g.Key.Currency, orig, rate, php);
            })
            .Where(d => d.OriginalAmountCentavos != 0 || d.PhpEquivalentCentavos != 0)
            .ToList();

    /// <summary>
    /// Returns net amount in centavos. Positive = increases the P&L line naturally
    /// (revenue credit-side, expense debit-side).
    /// </summary>
    public static long NetAmount(string accountType, decimal debit, decimal credit) =>
        accountType == "Revenue"
            ? (long)Math.Round((credit - debit) * 100)
            : (long)Math.Round((debit - credit) * 100);
}
