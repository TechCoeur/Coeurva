namespace Coeurva.Api.Services;

/// <summary>Pure helpers for the Payments page (CRVA-94): method labels, summary math, void-status rules. No I/O.</summary>
public static class PaymentMethodLabels
{
    public const string Other = "Other";

    /// <summary>Maps the raw method/provider onto the label shown in the method breakdown; unknown → "Other".</summary>
    public static string Normalize(string? method, string? provider = null)
    {
        var m = (method ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
        return m switch
        {
            "cash" => "Cash",
            "cheque" or "check" => "Cheque",
            "bank_transfer" or "bank" or "banktransfer" => "Bank transfer",
            "gcash" => "GCash",
            "maya" or "paymaya" => "Maya",
            "card" or "credit_card" or "debit_card" => "Card",
            _ => Other,
        };
    }

    /// <summary>Filter values accepted by the API (label, lowercase) → the raw method values it covers.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> RawValuesByLabel =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cash"] = ["cash"],
            ["Cheque"] = ["cheque", "check"],
            ["Bank transfer"] = ["bank_transfer", "bank", "banktransfer"],
            ["GCash"] = ["gcash"],
            ["Maya"] = ["maya", "paymaya"],
            ["Card"] = ["card", "credit_card", "debit_card"],
        };
}

/// <summary>One pre-aggregated group (method, currency) of payments in the period.</summary>
public sealed record PaymentSummaryInput(string? Method, string? Currency, decimal Amount, decimal PhpAmount, int Count, DateTime? RateDate);

public sealed record MethodShare(string Method, decimal Amount, int Count, decimal SharePct);
public sealed record CurrencyTotal(string Currency, decimal ForeignAmount, decimal PhpAmount, decimal Rate, DateTime? RateDate);
public sealed record PaymentSummary(
    decimal Total, decimal PreviousTotal, decimal? DeltaPct, int Count,
    List<MethodShare> ByMethod, List<CurrencyTotal> ByCurrency, decimal FxReceivedPhp);

public static class PaymentSummaryBuilder
{
    /// <summary>All amounts are in PHP-equivalent pesos so mixed-currency receipts add up.</summary>
    public static PaymentSummary Build(IEnumerable<PaymentSummaryInput> current, decimal previousTotal)
    {
        var rows = current.ToList();
        var total = rows.Sum(r => r.PhpAmount);

        var byMethod = rows
            .GroupBy(r => PaymentMethodLabels.Normalize(r.Method))
            .Select(g => new MethodShare(
                g.Key, g.Sum(r => r.PhpAmount), g.Sum(r => r.Count),
                total == 0 ? 0 : Math.Round(g.Sum(r => r.PhpAmount) / total * 100, 1)))
            .OrderByDescending(m => m.Amount).ThenBy(m => m.Method, StringComparer.Ordinal)
            .ToList();

        var byCurrency = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Currency) && !string.Equals(r.Currency, "PHP", StringComparison.OrdinalIgnoreCase))
            .GroupBy(r => r.Currency!.ToUpperInvariant())
            .Select(g =>
            {
                var foreign = g.Sum(r => r.Amount);
                var php = g.Sum(r => r.PhpAmount);
                return new CurrencyTotal(g.Key, foreign, php, foreign == 0 ? 0 : Math.Round(php / foreign, 6), g.Max(r => r.RateDate));
            })
            .OrderBy(c => c.Currency, StringComparer.Ordinal)
            .ToList();

        decimal? delta = previousTotal == 0 ? null : Math.Round((total - previousTotal) / Math.Abs(previousTotal) * 100, 1);
        return new PaymentSummary(total, previousTotal, delta, rows.Sum(r => r.Count), byMethod, byCurrency, byCurrency.Sum(c => c.PhpAmount));
    }
}

public static class PaymentVoidRules
{
    /// <summary>
    /// Status an invoice returns to after one of its payments is voided.
    /// A previously 'paid' invoice reopens as 'overdue' when past due, else 'sent'; other statuses are kept.
    /// </summary>
    public static string StatusAfterVoid(string currentStatus, DateTimeOffset? dueDate, DateTimeOffset now) =>
        currentStatus == "paid"
            ? (dueDate is { } d && d < now ? "overdue" : "sent")
            : currentStatus;
}
