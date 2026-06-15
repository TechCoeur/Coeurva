namespace Coeurva.Api.Models;

public sealed record TrialBalanceLine(
    Guid AccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    decimal TotalDebit,
    decimal TotalCredit
)
{
    public decimal Balance => AccountType is "asset" or "expense"
        ? TotalDebit - TotalCredit
        : TotalCredit - TotalDebit;
}
