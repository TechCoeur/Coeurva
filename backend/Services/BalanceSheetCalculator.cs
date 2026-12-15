using Coeurva.Api.DTOs.Reports;

namespace Coeurva.Api.Services;

/// <summary>
/// Pure statement-of-financial-position builder (no I/O). Amounts are centavos.
///
/// Decisions (CRVA-95; defaults for OQ-102-1..3, flagged for product sign-off):
///  • OQ-102-1 fiscal year = calendar year (starts 1 Jan of the as-of year).
///  • OQ-102-2 balances are historic-rate PHP as posted to the ledger (no revaluation).
///  • OQ-102-3 sections by AccountType + code range: assets 1000–1099 current, ≥ 1100 non-current;
///    liabilities &lt; 2500 current, ≥ 2500 non-current; equity 3xxx. Revenue/expense accounts are not listed —
///    they roll into equity as "Retained earnings (prior years)" and "Current year earnings".
///  • Normal balance: asset = debit − credit; liability/equity = credit − debit. A contra account therefore shows negative.
/// </summary>
public static class BalanceSheetCalculator
{
    public const int NonCurrentAssetFrom = 1100;
    public const int NonCurrentLiabilityFrom = 2500;

    public static DateOnly FiscalYearStart(DateOnly asOf) => new(asOf.Year, 1, 1);

    public static BalanceSheetResponse Build(
        IEnumerable<LedgerBalanceRaw> current,
        IEnumerable<LedgerBalanceRaw>? comparison,
        DateOnly asOf,
        DateOnly? compareAsOf,
        string currency,
        DateTimeOffset generatedAt)
    {
        var cur = current.ToList();
        var cmp = comparison?.ToList();

        var curStmt = Compute(cur);
        var cmpStmt = cmp is null ? null : Compute(cmp);

        // Union of accounts so a comparison-only account still shows (with a zero current balance).
        var sections = new List<BsSection>();
        foreach (var (key, title, group) in SectionDefs)
        {
            var accounts = curStmt.Accounts.Where(a => a.Section == key).Select(a => a.Key)
                .Union(cmpStmt?.Accounts.Where(a => a.Section == key).Select(a => a.Key) ?? [])
                .Distinct().OrderBy(k => k.Code, StringComparer.Ordinal).ToList();

            var rows = accounts.Select(k => new BsAccount(
                k.AccountId, k.Code, k.Name,
                curStmt.BalanceOf(k),
                cmpStmt is null ? null : cmpStmt.BalanceOf(k))).ToList();

            if (key == "equity")
            {
                rows.Add(new BsAccount(null, "", "Retained earnings (prior years)", curStmt.PriorEarnings, cmpStmt?.PriorEarnings));
                rows.Add(new BsAccount(null, "", "Current year earnings", curStmt.CurrentEarnings, cmpStmt?.CurrentEarnings));
            }

            sections.Add(new BsSection(key, title, group, rows,
                rows.Sum(r => r.Balance),
                cmpStmt is null ? null : rows.Sum(r => r.CompareBalance ?? 0)));
        }

        var totals = TotalsOf(sections, compare: false);
        var cmpTotals = cmpStmt is null ? null : TotalsOf(sections, compare: true);

        return new BalanceSheetResponse(
            asOf, compareAsOf, FiscalYearStart(asOf), currency, generatedAt,
            sections, totals, cmpTotals,
            IsBalanced: totals.Difference == 0,
            HasData: cur.Any(l => l.DebitCentavos != 0 || l.CreditCentavos != 0));
    }

    public static string SectionOf(string accountType, string accountCode)
    {
        var numeric = int.TryParse(accountCode, out var n) ? n : 0;
        return accountType.ToLowerInvariant() switch
        {
            "asset" => numeric >= NonCurrentAssetFrom ? "non_current_assets" : "current_assets",
            "liability" => numeric >= NonCurrentLiabilityFrom ? "non_current_liabilities" : "current_liabilities",
            "equity" => "equity",
            _ => "", // revenue / expense → folded into equity
        };
    }

    private static readonly (string Key, string Title, string Group)[] SectionDefs =
    [
        ("current_assets", "Current assets", "assets"),
        ("non_current_assets", "Non-current assets", "assets"),
        ("current_liabilities", "Current liabilities", "liabilities"),
        ("non_current_liabilities", "Non-current liabilities", "liabilities"),
        ("equity", "Equity", "equity"),
    ];

    private sealed record Acct((Guid AccountId, string Code, string Name) Key, string Section, long Balance);

    private sealed class Statement(List<Acct> accounts, long prior, long current)
    {
        public List<Acct> Accounts { get; } = accounts;
        public long PriorEarnings { get; } = prior;
        public long CurrentEarnings { get; } = current;
        public long BalanceOf((Guid AccountId, string Code, string Name) key) =>
            Accounts.Where(a => a.Key == key).Sum(a => a.Balance);
    }

    private static Statement Compute(List<LedgerBalanceRaw> lines)
    {
        var accounts = new List<Acct>();
        long prior = 0, total = 0;

        foreach (var l in lines)
        {
            var type = l.AccountType.ToLowerInvariant();
            if (type is "revenue" or "expense" or "cogs")
            {
                // Earnings = revenue (credit − debit) − expense (debit − credit) = Σ (credit − debit) over both.
                total += l.CreditCentavos - l.DebitCentavos;
                prior += l.PriorCreditCentavos - l.PriorDebitCentavos;
                continue;
            }

            var section = SectionOf(type, l.AccountCode);
            if (section == "") continue;
            var balance = type == "asset"
                ? l.DebitCentavos - l.CreditCentavos
                : l.CreditCentavos - l.DebitCentavos;
            accounts.Add(new Acct((l.AccountId, l.AccountCode, l.AccountName), section, balance));
        }

        return new Statement(accounts, prior, total - prior);
    }

    private static BsTotals TotalsOf(List<BsSection> sections, bool compare)
    {
        long Sum(string group) => sections.Where(s => s.Group == group)
            .Sum(s => compare ? s.CompareSubtotal ?? 0 : s.Subtotal);
        var a = Sum("assets");
        var l = Sum("liabilities");
        var e = Sum("equity");
        return new BsTotals(a, l, e, l + e, a - (l + e));
    }
}
