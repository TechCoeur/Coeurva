namespace Coeurva.Api.DTOs.Reports;

/// <summary>Ledger totals per account: balance before the period (Opening*) and movements inside it (Movement*), centavos.</summary>
public record CashFlowRaw(
    Guid AccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    string? Category,
    long OpeningDebitCentavos,
    long OpeningCreditCentavos,
    long MovementDebitCentavos,
    long MovementCreditCentavos);

public record CfLine(Guid? AccountId, string Code, string Name, long Amount);

public record CfSection(List<CfLine> Items, long Total);

public record CfOperating(long NetIncome, List<CfLine> Adjustments, List<CfLine> WorkingCapital, long Total);

public record CashFlowResponse(
    DateOnly From,
    DateOnly To,
    string Currency,
    DateTimeOffset GeneratedAt,
    CfOperating Operating,
    CfSection Investing,
    CfSection Financing,
    CfSection Uncategorised,
    long OpeningCash,
    long NetChange,
    long ClosingCash,
    long ReconciliationDifference,
    bool IsReconciled,
    bool HasData);
