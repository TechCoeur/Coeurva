using Coeurva.Api.Models;

namespace Coeurva.Api.Services.Bills;

public static class BillStatus
{
    public const string Draft = "draft", Open = "open", PartiallyPaid = "partially_paid", Paid = "paid", Void = "void";
}

public sealed record BillLineDraft(string Description, string AccountCode, decimal Amount);

/// <summary>
/// Pure AP rules (CRVA-99): validation, PHP conversion, balanced journal lines and status transitions.
/// Kept free of I/O so every posting rule is unit/property-testable. The ledger is in PHP centavos.
/// </summary>
public static class BillRules
{
    public static long ToCentavos(decimal amount, decimal fxRate) =>
        (long)Math.Round(amount * fxRate * 100m, MidpointRounding.AwayFromZero);

    public static decimal Total(IEnumerable<BillLineDraft> lines) => lines.Sum(l => Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero));

    public static List<string> Validate(string billNumber, DateOnly billDate, DateOnly dueDate, string currency, decimal fxRate, IReadOnlyList<BillLineDraft> lines)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(billNumber)) errors.Add("Bill number is required.");
        if (dueDate < billDate) errors.Add("Due date cannot be before the bill date.");
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) errors.Add("Currency must be a 3-letter code.");
        if (fxRate <= 0) errors.Add("Exchange rate must be greater than zero.");
        if (!string.Equals(currency?.Trim(), "PHP", StringComparison.OrdinalIgnoreCase) && fxRate == 1m)
            errors.Add("Foreign-currency bills need an exchange rate to PHP.");
        if (lines.Count == 0) errors.Add("Add at least one line item.");
        if (lines.Any(l => string.IsNullOrWhiteSpace(l.Description))) errors.Add("Every line needs a description.");
        if (lines.Any(l => string.IsNullOrWhiteSpace(l.AccountCode))) errors.Add("Every line needs an account.");
        if (lines.Any(l => l.Amount <= 0)) errors.Add("Line amounts must be greater than zero.");
        return errors;
    }

    /// <summary>Dr each expense/asset account, Cr Accounts Payable for the sum of the debits (so the entry always balances, even after rounding).</summary>
    public static List<JournalEntryLineInput> BuildBillLines(Guid apAccountId, IEnumerable<(Guid AccountId, decimal Amount)> lines, decimal fxRate, string memo)
    {
        var debits = lines.GroupBy(l => l.AccountId)
            .Select(g => new JournalEntryLineInput(g.Key, ToCentavos(g.Sum(x => x.Amount), fxRate), 0, memo))
            .ToList();
        debits.Add(new JournalEntryLineInput(apAccountId, 0, debits.Sum(d => d.DebitAmount), memo));
        return debits;
    }

    public static List<JournalEntryLineInput> BuildPaymentLines(Guid apAccountId, Guid cashAccountId, long phpCentavos, string memo) =>
    [
        new(apAccountId, phpCentavos, 0, memo),
        new(cashAccountId, 0, phpCentavos, memo),
    ];

    /// <summary>PHP centavos settled by a payment. Paying the whole remaining balance settles the remaining PHP exactly (no rounding residue).</summary>
    public static long PaymentPhpCentavos(decimal amount, decimal outstanding, decimal fxRate, long remainingPhpCentavos) =>
        amount == outstanding ? remainingPhpCentavos : Math.Min(ToCentavos(amount, fxRate), remainingPhpCentavos);

    public static string? ValidatePayment(string status, decimal outstanding, decimal amount, DateOnly paidAt, DateOnly billDate)
    {
        if (status is not (BillStatus.Open or BillStatus.PartiallyPaid)) return "Only approved, unpaid bills can receive payments.";
        if (amount <= 0) return "Payment amount must be greater than zero.";
        if (amount > outstanding) return "Payment exceeds the outstanding balance.";
        if (paidAt < billDate) return "Payment date cannot be before the bill date.";
        return null;
    }

    public static string StatusAfterPayment(decimal total, decimal paid) =>
        paid <= 0 ? BillStatus.Open : paid >= total ? BillStatus.Paid : BillStatus.PartiallyPaid;

    public static bool IsOverdue(string status, DateOnly dueDate, DateOnly today) =>
        status is BillStatus.Open or BillStatus.PartiallyPaid && dueDate < today;
}
