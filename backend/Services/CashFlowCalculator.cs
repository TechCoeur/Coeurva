using Coeurva.Api.DTOs.Reports;

namespace Coeurva.Api.Services;

public static class CashFlowCategories
{
    public const string Cash = "cash";
    public const string WorkingCapital = "working_capital";
    public const string NonCash = "non_cash";
    public const string Investing = "investing";
    public const string Financing = "financing";
    public const string Excluded = "excluded";

    public static readonly string[] All = [Cash, WorkingCapital, NonCash, Investing, Financing, Excluded];
}

/// <summary>
/// Pure indirect-method cash-flow builder (no I/O). Amounts are centavos.
///
/// Defaults for OQ-103-1..4 (CRVA-96; flagged for product sign-off):
///  • OQ-103-1 indirect method only.
///  • OQ-103-2 cash accounts = category "cash"; default is account code 1010 (seeded "Cash"). Others via the Chart of Accounts selector.
///  • OQ-103-3 FX gains/losses are realised P&amp;L and flow through net income; no separate unrealised line.
///  • OQ-103-4 no forecast.
///
/// Mechanics: Σ(all movements) = 0 for balanced journals, so Δcash = net income + Σ −(Δ non-cash balance-sheet accounts).
/// Each non-cash balance-sheet account's cash effect is −(debit − credit) movement, bucketed by category.
/// Balance-sheet accounts categorised "non_cash" (accumulated depreciation/amortisation, whose credit is the add-back for
/// the non-cash expense already inside net income) are listed as operating adjustments. Accounts with no resolvable
/// category are reported under Uncategorised (included in net change so the statement still ties).
/// </summary>
public static class CashFlowCalculator
{
    public static string? DefaultCategory(string type, string code, string name)
    {
        var t = type.ToLowerInvariant();
        var n = name.ToLowerInvariant();
        var isDep = n.Contains("depreciation") || n.Contains("amortization") || n.Contains("amortisation");
        var num = int.TryParse(code, out var c) ? c : -1;

        switch (t)
        {
            case "revenue": return null; // P&L: part of net income, no category needed
            case "expense": return isDep ? CashFlowCategories.NonCash : null;
            case "asset":
                if (isDep) return CashFlowCategories.NonCash;
                if (num == 1010) return CashFlowCategories.Cash;
                if (num is >= 1020 and <= 1099) return CashFlowCategories.WorkingCapital;
                if (num >= 1100) return CashFlowCategories.Investing;
                return "";
            case "liability":
                if (num is >= 2000 and < 2500) return CashFlowCategories.WorkingCapital;
                if (num >= 2500) return CashFlowCategories.Financing;
                return "";
            case "equity": return CashFlowCategories.Financing;
            default: return "";
        }
    }

    public static CashFlowResponse Build(
        IEnumerable<CashFlowRaw> rows, DateOnly from, DateOnly to, string currency, DateTimeOffset generatedAt)
    {
        var list = rows.ToList();
        long netIncome = 0, openingCash = 0, closingCash = 0;
        var adjustments = new List<CfLine>();
        var working = new List<CfLine>();
        var investing = new List<CfLine>();
        var financing = new List<CfLine>();
        var uncategorised = new List<CfLine>();
        long cashMovement = 0;

        foreach (var r in list)
        {
            var type = r.AccountType.ToLowerInvariant();
            var net = r.MovementDebitCentavos - r.MovementCreditCentavos; // debit-positive movement
            var open = r.OpeningDebitCentavos - r.OpeningCreditCentavos;
            var cat = string.IsNullOrWhiteSpace(r.Category) ? DefaultCategory(type, r.AccountCode, r.AccountName) : r.Category;

            if (type is "revenue" or "expense" or "cogs")
            {
                netIncome += -net;
                continue;
            }

            if (cat == CashFlowCategories.Cash)
            {
                openingCash += open;
                closingCash += open + net;
                cashMovement += net;
                continue;
            }

            var effect = -net; // cash effect of this balance-sheet movement
            if (effect == 0) continue;
            var line = new CfLine(r.AccountId, r.AccountCode, r.AccountName, effect);

            switch (cat)
            {
                case CashFlowCategories.NonCash: adjustments.Add(line); break; // e.g. accumulated depreciation = the add-back
                case CashFlowCategories.Excluded: break; // intentionally ignored (breaks reconciliation; shown as a warning)
                case CashFlowCategories.WorkingCapital: working.Add(line); break;
                case CashFlowCategories.Investing: investing.Add(line); break;
                case CashFlowCategories.Financing: financing.Add(line); break;
                default: uncategorised.Add(line); break;
            }
        }

        static long Sum(List<CfLine> l) => l.Sum(x => x.Amount);
        var opTotal = netIncome + Sum(adjustments) + Sum(working);
        var netChange = opTotal + Sum(investing) + Sum(financing) + Sum(uncategorised);
        var diff = closingCash - (openingCash + netChange);

        return new CashFlowResponse(
            from, to, currency, generatedAt,
            new CfOperating(netIncome, Order(adjustments), Order(working), opTotal),
            new CfSection(Order(investing), Sum(investing)),
            new CfSection(Order(financing), Sum(financing)),
            new CfSection(Order(uncategorised), Sum(uncategorised)),
            openingCash, netChange, closingCash, diff, diff == 0,
            HasData: list.Any(r => r.MovementDebitCentavos != 0 || r.MovementCreditCentavos != 0 || r.OpeningDebitCentavos != 0 || r.OpeningCreditCentavos != 0));
    }

    private static List<CfLine> Order(List<CfLine> l) => l.OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
}
