namespace Coeurva.Api.DTOs.Reports;

/// <summary>Ledger totals per account up to an as-of date, in centavos. Prior* = movements dated before the fiscal-year start.</summary>
public record LedgerBalanceRaw(
    Guid AccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    long DebitCentavos,
    long CreditCentavos,
    long PriorDebitCentavos,
    long PriorCreditCentavos);

public record BsAccount(Guid? AccountId, string Code, string Name, long Balance, long? CompareBalance);

public record BsSection(string Key, string Title, string Group, List<BsAccount> Accounts, long Subtotal, long? CompareSubtotal);

public record BsTotals(long Assets, long Liabilities, long Equity, long LiabilitiesAndEquity, long Difference);

public record BalanceSheetResponse(
    DateOnly AsOf,
    DateOnly? CompareAsOf,
    DateOnly FiscalYearStart,
    string Currency,
    DateTimeOffset GeneratedAt,
    List<BsSection> Sections,
    BsTotals Totals,
    BsTotals? CompareTotals,
    bool IsBalanced,
    bool HasData);
