namespace Coeurva.Api.Models;

public sealed record TrialBalanceLine(
    Guid AccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    long TotalDebit,
    long TotalCredit
)
{
    public long Balance => AccountType is "asset" or "expense"
        ? TotalDebit - TotalCredit
        : TotalCredit - TotalDebit;
}
