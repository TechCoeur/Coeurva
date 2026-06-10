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
    List<ConsolidatedReportRow> Rows
);

public record PlLineRaw(
    Guid? SubAccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    decimal TotalDebit,
    decimal TotalCredit
);
