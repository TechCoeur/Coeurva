namespace Coeurva.Api.DTOs.Reports;

public record SubAccountSummary(Guid Id, string Name);

public record ConsolidatedReportRow(
    string AccountCode,
    string AccountName,
    string AccountType,
    Dictionary<string, long> AmountsBySubAccount,
    long TotalAmount
);

public record ConsolidatedPLResponse(
    List<SubAccountSummary> SubAccounts,
    List<ConsolidatedReportRow> Rows,
    List<ForeignCurrencyDetail>? ForeignDetails = null
);

/// <summary>
/// The part of an account's P&amp;L amount that came from foreign-currency invoices:
/// original amount, the (weighted-average) rate used, and the PHP equivalent. Section totals stay in PHP.
/// </summary>
public record ForeignCurrencyDetail(
    string AccountCode,
    string AccountName,
    string AccountType,
    string Currency,
    long OriginalAmountCentavos,
    decimal FxRateUsed,
    long PhpEquivalentCentavos
);

public record PlForeignLineRaw(
    string AccountCode,
    string AccountName,
    string AccountType,
    string Currency,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal OriginalDebit,
    decimal OriginalCredit
);

public record PlLineRaw(
    Guid? SubAccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    decimal TotalDebit,
    decimal TotalCredit
);
