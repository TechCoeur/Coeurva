using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public record JournalEntryWithLines(
    JournalEntry Entry,
    IReadOnlyList<JournalEntryLineDetail> Lines);

public record JournalEntryLineDetail(
    Guid Id,
    Guid AccountId,
    string AccountCode,
    string AccountName,
    long DebitAmount,
    long CreditAmount,
    string? Description);

public record PagedJournalEntries(
    IReadOnlyList<JournalEntry> Items,
    int Total,
    int Page,
    int Limit);

public interface IJournalEntryRepository
{
    Task<JournalEntry> InsertAsync(JournalEntry entry, CancellationToken cancellationToken = default);
    Task<IEnumerable<JournalEntry>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task<PagedJournalEntries> GetPagedAsync(Guid tenantId, DateOnly? dateFrom, DateOnly? dateTo, string? referenceType, int page, int limit, CancellationToken cancellationToken = default);
    Task<JournalEntryWithLines?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class JournalEntryRepository(DapperContext dapperContext, IChainHashService chainHashService, ITenantContext tenantContext) : IJournalEntryRepository
{
    public async Task<JournalEntry> InsertAsync(JournalEntry entry, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var previousHash = await connection.ExecuteScalarAsync<string?>(
            """
            SELECT chain_hash
            FROM journal_entries
            WHERE tenant_id = @TenantId AND is_deleted = false
            ORDER BY created_at DESC, id DESC
            LIMIT 1
            """,
            new { entry.TenantId },
            transaction);

        var chainHash = chainHashService.ComputeHash(
            entry.Id.ToString(),
            entry.EntryNumber,
            entry.Amount,
            entry.EntryDate,
            previousHash ?? ChainHashService.Genesis);

        entry.ChainHash = chainHash;
        entry.SubAccountId = tenantContext.ActiveSubAccountId;

        await connection.ExecuteAsync(
            """
            INSERT INTO journal_entries (id, tenant_id, sub_account_id, entry_number, amount, entry_date, chain_hash, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, @SubAccountId, @EntryNumber, @Amount, @EntryDate, @ChainHash, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                entry.Id,
                entry.TenantId,
                entry.SubAccountId,
                entry.EntryNumber,
                entry.Amount,
                entry.EntryDate,
                entry.ChainHash,
                CreatedAt = entry.CreatedAt == default ? DateTime.UtcNow : entry.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            },
            transaction);

        transaction.Commit();
        return entry;
    }

    public async Task<IEnumerable<JournalEntry>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var deletedFilter = includeDeleted ? string.Empty : "AND is_deleted = false";

        var sql = $"""
            SELECT * FROM journal_entries
            WHERE tenant_id = @TenantId {deletedFilter} {subAccountFilter}
            ORDER BY created_at DESC
            """;

        return await connection.QueryAsync<JournalEntry>(sql,
            new { TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId });
    }

    public async Task<PagedJournalEntries> GetPagedAsync(
        Guid tenantId,
        DateOnly? dateFrom,
        DateOnly? dateTo,
        string? referenceType,
        int page,
        int limit,
        CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var dateSql = dateFrom.HasValue  ? "AND entry_date >= @DateFrom" : string.Empty;
        dateSql    += dateTo.HasValue    ? " AND entry_date <= @DateTo"  : string.Empty;
        var refSql  = !string.IsNullOrEmpty(referenceType)
            ? "AND reference_type = @ReferenceType"
            : string.Empty;

        var where = $"WHERE tenant_id = @TenantId AND is_deleted = false {subAccountFilter} {dateSql} {refSql}";

        var countSql = $"SELECT COUNT(*) FROM journal_entries {where}";
        var itemsSql = $"""
            SELECT * FROM journal_entries
            {where}
            ORDER BY entry_date DESC, created_at DESC
            LIMIT @Limit OFFSET @Offset
            """;

        var p = new
        {
            TenantId      = tenantId,
            SubAccountId  = tenantContext.ActiveSubAccountId,
            DateFrom      = dateFrom.HasValue ? dateFrom.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
            DateTo        = dateTo.HasValue   ? dateTo.Value.ToDateTime(TimeOnly.MinValue)   : (DateTime?)null,
            ReferenceType = referenceType,
            Limit         = limit,
            Offset        = (page - 1) * limit
        };

        var total = await connection.ExecuteScalarAsync<int>(countSql, p);
        var items = (await connection.QueryAsync<JournalEntry>(itemsSql, p)).AsList();

        return new PagedJournalEntries(items, total, page, limit);
    }

    public async Task<JournalEntryWithLines?> GetByIdWithLinesAsync(
        Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var entry = await connection.QuerySingleOrDefaultAsync<JournalEntry>(
            """
            SELECT * FROM journal_entries
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
            """,
            new { Id = id, TenantId = tenantId });

        if (entry is null) return null;

        var lines = await connection.QueryAsync<JournalEntryLineDetail>(
            """
            SELECT
                jel.id            AS Id,
                coa.id            AS AccountId,
                coa.account_code  AS AccountCode,
                coa.account_name  AS AccountName,
                jel.debit_amount  AS DebitAmount,
                jel.credit_amount AS CreditAmount,
                jel.description   AS Description
            FROM journal_entry_lines jel
            JOIN chart_of_accounts  coa ON coa.id = jel.account_id
            WHERE jel.journal_entry_id = @JournalEntryId
              AND jel.is_deleted = false
            ORDER BY jel.created_at
            """,
            new { JournalEntryId = id });

        return new JournalEntryWithLines(entry, lines.AsList());
    }

    public async Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE journal_entries
            SET is_deleted = true, deleted_at = @DeletedAt, updated_at = @UpdatedAt
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false AND is_posted = false
            """,
            new { Id = id, TenantId = tenantId, DeletedAt = now, UpdatedAt = now },
            transaction);

        if (affected == 0)
        {
            transaction.Rollback();
            return;
        }

        transaction.Commit();
    }
}
