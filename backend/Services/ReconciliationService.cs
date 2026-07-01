using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public record MatchCandidate(
    Guid JournalEntryId,
    string EntryNumber,
    DateOnly EntryDate,
    string Description,
    long Amount,
    string Confidence,
    string Reason);

public record UnmatchedBankTransaction(
    Guid Id,
    string BankAccountName,
    DateOnly TransactionDate,
    string Description,
    long Amount,
    string? Reference,
    DateTime ImportedAt);

public record UnmatchedJournalLine(
    Guid JournalEntryId,
    string EntryNumber,
    DateOnly EntryDate,
    string Description,
    long DebitAmount,
    long CreditAmount);

public interface IReconciliationService
{
    Task<IReadOnlyList<MatchCandidate>> FindMatchesAsync(Guid bankTransactionId, Guid tenantId, CancellationToken ct = default);
    Task<(IReadOnlyList<UnmatchedBankTransaction> BankTransactions, IReadOnlyList<UnmatchedJournalLine> JournalLines)> GetUnmatchedAsync(Guid tenantId, CancellationToken ct = default);
}

public class ReconciliationService(DapperContext dapperContext) : IReconciliationService
{
    // Cash account code used to find candidate journal lines
    private const string CashAccountCode = "1010";

    public async Task<IReadOnlyList<MatchCandidate>> FindMatchesAsync(Guid bankTransactionId, Guid tenantId, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();

        var bt = await conn.QuerySingleOrDefaultAsync<(DateOnly date, long amount)>(
            """
            SELECT transaction_date, amount FROM bank_transactions
            WHERE id = @Id AND tenant_id = @TenantId
            """,
            new { Id = bankTransactionId, TenantId = tenantId });

        if (bt == default) return [];

        var rows = await conn.QueryAsync<MatchRow>(
            """
            SELECT
                je.id              AS JournalEntryId,
                je.entry_number    AS EntryNumber,
                je.entry_date      AS EntryDate,
                je.description     AS Description,
                jl.debit_amount    AS DebitAmount,
                jl.credit_amount   AS CreditAmount
            FROM journal_entry_lines jl
            JOIN journal_entries je ON je.id = jl.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = jl.chart_of_account_id
            WHERE je.tenant_id = @TenantId
              AND je.is_deleted = false
              AND jl.is_deleted = false
              AND coa.account_code = @CashCode
              AND (jl.debit_amount = @Amount OR jl.credit_amount = @Amount)
              AND je.entry_date BETWEEN @DateFrom AND @DateTo
              AND NOT EXISTS (
                  SELECT 1 FROM bank_transactions bt2
                  WHERE bt2.matched_journal_entry_id = je.id AND bt2.is_reconciled = true
              )
            ORDER BY ABS(EXTRACT(EPOCH FROM (je.entry_date::timestamp - @Date::timestamp)))
            """,
            new
            {
                TenantId = tenantId,
                CashCode = CashAccountCode,
                Amount = bt.amount,
                DateFrom = bt.date.AddDays(-2),
                DateTo = bt.date.AddDays(2),
                Date = bt.date
            });

        return rows.Select(r =>
        {
            int daysDiff = Math.Abs(r.EntryDate.DayNumber - bt.date.DayNumber);
            string confidence = daysDiff == 0 ? "exact" : daysDiff == 1 ? "likely" : "possible";
            string reason = daysDiff == 0
                ? "Exact date and amount match"
                : $"Amount match, {daysDiff} day(s) apart";

            return new MatchCandidate(
                r.JournalEntryId,
                r.EntryNumber,
                r.EntryDate,
                r.Description ?? "",
                bt.amount,
                confidence,
                reason);
        }).ToList();
    }

    private sealed record MatchRow(
        Guid JournalEntryId,
        string EntryNumber,
        DateOnly EntryDate,
        string? Description,
        long DebitAmount,
        long CreditAmount);

    public async Task<(IReadOnlyList<UnmatchedBankTransaction>, IReadOnlyList<UnmatchedJournalLine>)> GetUnmatchedAsync(Guid tenantId, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();

        var bankRows = await conn.QueryAsync<UnmatchedBankTransaction>(
            """
            SELECT
                id                AS Id,
                bank_account_name AS BankAccountName,
                transaction_date  AS TransactionDate,
                description       AS Description,
                amount            AS Amount,
                reference         AS Reference,
                imported_at       AS ImportedAt
            FROM bank_transactions
            WHERE tenant_id = @TenantId AND is_reconciled = false
            ORDER BY transaction_date DESC
            """,
            new { TenantId = tenantId });

        var journalRows = await conn.QueryAsync<UnmatchedJournalLine>(
            """
            SELECT
                je.id           AS JournalEntryId,
                je.entry_number AS EntryNumber,
                je.entry_date   AS EntryDate,
                je.description  AS Description,
                jl.debit_amount  AS DebitAmount,
                jl.credit_amount AS CreditAmount
            FROM journal_entry_lines jl
            JOIN journal_entries je ON je.id = jl.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = jl.chart_of_account_id
            WHERE je.tenant_id = @TenantId
              AND je.is_deleted = false
              AND jl.is_deleted = false
              AND coa.account_code = @CashCode
              AND NOT EXISTS (
                  SELECT 1 FROM bank_transactions bt
                  WHERE bt.matched_journal_entry_id = je.id AND bt.is_reconciled = true
              )
            ORDER BY je.entry_date DESC
            """,
            new { TenantId = tenantId, CashCode = CashAccountCode });

        return (bankRows.ToList(), journalRows.ToList());
    }
}
