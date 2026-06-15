using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Models;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

public interface ILedgerService
{
    Task<JournalEntry> PostJournalEntryAsync(JournalEntryInput input, NpgsqlTransaction? tx = null);
    Task<long> GetAccountBalanceAsync(Guid accountId, DateOnly asOf);
    Task<List<TrialBalanceLine>> GetTrialBalanceAsync(Guid tenantId, DateOnly asOf);
}

public sealed class LedgerService(DapperContext dapperContext) : ILedgerService
{
    // Account types where the normal balance is a debit.
    private static readonly HashSet<string> DebitNormalTypes =
        new(StringComparer.OrdinalIgnoreCase) { "asset", "expense" };

    public async Task<JournalEntry> PostJournalEntryAsync(
        JournalEntryInput input, NpgsqlTransaction? tx = null)
    {
        if (input.Lines is not { Count: > 0 })
            throw new ArgumentException("A journal entry must have at least one line.", nameof(input));

        var totalDebit  = input.Lines.Sum(l => l.DebitAmount);
        var totalCredit = input.Lines.Sum(l => l.CreditAmount);

        if (totalDebit != totalCredit)
            throw new InvalidOperationException(
                $"Debits and credits must be equal. Received debits = {totalDebit}, credits = {totalCredit}.");

        bool ownTransaction = tx is null;
        NpgsqlConnection? ownedConn = null;

        NpgsqlConnection conn;
        if (tx is not null)
        {
            conn = tx.Connection
                ?? throw new InvalidOperationException("Provided NpgsqlTransaction has no open connection.");
        }
        else
        {
            ownedConn = (NpgsqlConnection)dapperContext.CreateConnection();
            await ownedConn.OpenAsync();
            conn = ownedConn;
            tx   = await conn.BeginTransactionAsync() as NpgsqlTransaction
                   ?? throw new InvalidOperationException("Failed to begin NpgsqlTransaction.");
        }

        try
        {
            var entryId     = Guid.NewGuid();
            var now         = DateTime.UtcNow;
            var entryNumber = $"JE-{input.EntryDate:yyyyMMdd}-{entryId.ToString()[..8].ToUpper()}";

            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entries
                    (id, tenant_id, sub_account_id, entry_number, amount, entry_date, description,
                     reference_type, reference_id, is_posted, created_by, created_at, updated_at)
                VALUES
                    (@Id, @TenantId, @SubAccountId, @EntryNumber, 0, @EntryDate, @Description,
                     @ReferenceType, @ReferenceId, true, @CreatedBy, @Now, @Now)
                """,
                new
                {
                    Id            = entryId,
                    input.TenantId,
                    input.SubAccountId,
                    EntryNumber   = entryNumber,
                    EntryDate     = input.EntryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                    input.Description,
                    input.ReferenceType,
                    input.ReferenceId,
                    input.CreatedBy,
                    Now           = now
                },
                tx);

            foreach (var line in input.Lines)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO journal_entry_lines
                        (id, journal_entry_id, account_id, chart_of_account_id,
                         debit, credit, debit_amount, credit_amount,
                         description, tenant_id, created_at, updated_at)
                    VALUES
                        (@Id, @JournalEntryId, @AccountId, @AccountId,
                         0, 0, @DebitAmount, @CreditAmount,
                         @Description, @TenantId, @Now, @Now)
                    """,
                    new
                    {
                        Id             = Guid.NewGuid(),
                        JournalEntryId = entryId,
                        line.AccountId,
                        line.DebitAmount,
                        line.CreditAmount,
                        line.Description,
                        input.TenantId,
                        Now            = now
                    },
                    tx);
            }

            if (ownTransaction)
                await tx.CommitAsync();

            return new JournalEntry
            {
                Id          = entryId,
                TenantId    = input.TenantId,
                SubAccountId = input.SubAccountId,
                EntryDate   = new DateTimeOffset(input.EntryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
                CreatedAt   = now,
                UpdatedAt   = now
            };
        }
        catch
        {
            if (ownTransaction)
                await tx.RollbackAsync();
            throw;
        }
        finally
        {
            if (ownedConn is not null)
                await ownedConn.DisposeAsync();
        }
    }

    public async Task<long> GetAccountBalanceAsync(Guid accountId, DateOnly asOf)
    {
        using var conn = dapperContext.CreateConnection();

        var result = await conn.QuerySingleOrDefaultAsync<(long TotalDebit, long TotalCredit, string AccountType)>(
            """
            SELECT
                COALESCE(SUM(jel.debit_amount),  0) AS TotalDebit,
                COALESCE(SUM(jel.credit_amount), 0) AS TotalCredit,
                coa.account_type                     AS AccountType
            FROM journal_entry_lines jel
            JOIN journal_entries     je  ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts   coa ON coa.id = jel.account_id
            WHERE jel.account_id = @AccountId
              AND je.entry_date <= @AsOf
              AND je.is_posted = true
              AND je.is_deleted = false
            GROUP BY coa.account_type
            """,
            new { AccountId = accountId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) });

        if (result == default)
            return 0L;

        return DebitNormalTypes.Contains(result.AccountType)
            ? result.TotalDebit - result.TotalCredit
            : result.TotalCredit - result.TotalDebit;
    }

    public async Task<List<TrialBalanceLine>> GetTrialBalanceAsync(Guid tenantId, DateOnly asOf)
    {
        using var conn = dapperContext.CreateConnection();

        var rows = await conn.QueryAsync<TrialBalanceLine>(
            """
            SELECT
                coa.id           AS AccountId,
                coa.account_code AS AccountCode,
                coa.account_name AS AccountName,
                coa.account_type AS AccountType,
                COALESCE(SUM(jel.debit_amount),  0) AS TotalDebit,
                COALESCE(SUM(jel.credit_amount), 0) AS TotalCredit
            FROM chart_of_accounts coa
            LEFT JOIN journal_entry_lines jel ON jel.account_id = coa.id
            LEFT JOIN journal_entries     je  ON je.id = jel.journal_entry_id
                AND je.tenant_id  = @TenantId
                AND je.entry_date <= @AsOf
                AND je.is_posted  = true
                AND je.is_deleted = false
            WHERE coa.tenant_id  = @TenantId
              AND coa.is_deleted = false
            GROUP BY coa.id, coa.account_code, coa.account_name, coa.account_type
            ORDER BY coa.account_code
            """,
            new { TenantId = tenantId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) });

        return rows.ToList();
    }
}
