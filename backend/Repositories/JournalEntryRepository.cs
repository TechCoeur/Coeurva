using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IJournalEntryRepository
{
    Task<JournalEntry> InsertAsync(JournalEntry entry, CancellationToken cancellationToken = default);
}

public class JournalEntryRepository(DapperContext dapperContext, IChainHashService chainHashService) : IJournalEntryRepository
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
            WHERE tenant_id = @TenantId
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

        await connection.ExecuteAsync(
            """
            INSERT INTO journal_entries (id, tenant_id, entry_number, amount, entry_date, chain_hash, created_at, updated_at)
            VALUES (@Id, @TenantId, @EntryNumber, @Amount, @EntryDate, @ChainHash, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                entry.Id,
                entry.TenantId,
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
}
