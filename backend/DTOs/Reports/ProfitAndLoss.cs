namespace Coeurva.Api.DTOs.Reports;

/// <summary>One P&amp;L account line: amounts are centavos in the tenant default currency.</summary>
public record PlAccountRow(
    string AccountCode,
    string AccountName,
    string AccountType,
    long Amount,
    long PreviousAmount,
    long Delta,
    decimal? DeltaPct);

public record PlTotal(long Amount, long PreviousAmount, long Delta, decimal? DeltaPct);

public record PlRatios(decimal? GrossMarginPct, decimal? NetMarginPct, decimal? ExpenseRatioPct);

public record ProfitAndLossResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    DateTimeOffset CompareFrom,
    DateTimeOffset CompareTo,
    string Currency,
    List<PlAccountRow> Revenue,
    List<PlAccountRow> Cogs,
    List<PlAccountRow> Expenses,
    PlTotal TotalRevenue,
    PlTotal TotalCogs,
    PlTotal GrossProfit,
    PlTotal TotalExpenses,
    PlTotal NetIncome,
    PlRatios Ratios,
    bool HasData);
