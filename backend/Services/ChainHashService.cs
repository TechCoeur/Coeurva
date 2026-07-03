using System.Security.Cryptography;
using System.Text;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public enum ChainRecordStatus { Valid, Broken, Unknown }

public record ChainRecordResult(int SequencePosition, string Id, ChainRecordStatus Status, string SequenceNumber, string? StoredHash);

public record ChainVerificationResult(
    bool IsValid,
    int TotalRecords,
    int FirstBrokenAt,       // 0 when IsValid = true
    string? BrokenReason,
    IReadOnlyList<ChainRecordResult> Records);

public interface IChainHashService
{
    string ComputeHash(string entityId, string sequenceNumber, decimal amount, DateTimeOffset date, string previousHash);
    Task<ChainVerificationResult> VerifyChainAsync(Guid tenantId, string entity, CancellationToken cancellationToken = default);
}

public class ChainHashService(DapperContext dapperContext) : IChainHashService
{
    public const string Genesis = "COEURVA_CHAIN_GENESIS";

    public string ComputeHash(string entityId, string sequenceNumber, decimal amount, DateTimeOffset date, string previousHash)
    {
        var input = $"{entityId}|{sequenceNumber}|{amount:F4}|{date:O}|{previousHash}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public async Task<ChainVerificationResult> VerifyChainAsync(Guid tenantId, string entity, CancellationToken cancellationToken = default)
    {
        var (table, numberCol, dateCol) = ResolveEntity(entity);

        using var connection = dapperContext.CreateConnection();

        // Fetch all records in insertion order; alias columns to stable names for ChainRow mapping
        var rows = (await connection.QueryAsync<ChainRow>(
            $"""
            SELECT id::text              AS "Id",
                   {numberCol}           AS "SequenceNumber",
                   amount                AS "Amount",
                   {dateCol}             AS "EntityDate",
                   chain_hash            AS "ChainHash"
            FROM {table}
            WHERE tenant_id = @TenantId
            ORDER BY created_at ASC, id ASC
            """,
            new { TenantId = tenantId })).ToList();

        if (rows.Count == 0)
            return new ChainVerificationResult(true, 0, 0, null, []);

        var records = new List<ChainRecordResult>(rows.Count);
        var previous = Genesis;
        int firstBrokenAt = 0;
        string? brokenReason = null;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var position = i + 1;

            if (firstBrokenAt > 0)
            {
                // Everything after the first broken link is unverifiable
                records.Add(new ChainRecordResult(position, row.Id, ChainRecordStatus.Unknown, row.SequenceNumber, row.ChainHash));
                continue;
            }

            var entityDate = new DateTimeOffset(DateTime.SpecifyKind(row.EntityDate, DateTimeKind.Utc));
            var expected = ComputeHash(row.Id, row.SequenceNumber, row.Amount, entityDate, previous);

            if (!string.Equals(row.ChainHash, expected, StringComparison.OrdinalIgnoreCase))
            {
                firstBrokenAt = position;
                brokenReason  = $"Hash mismatch at position {position} (id={row.Id}). Expected {expected}, stored {row.ChainHash}.";
                records.Add(new ChainRecordResult(position, row.Id, ChainRecordStatus.Broken, row.SequenceNumber, row.ChainHash));
            }
            else
            {
                records.Add(new ChainRecordResult(position, row.Id, ChainRecordStatus.Valid, row.SequenceNumber, row.ChainHash));
                previous = row.ChainHash!;
            }
        }

        return new ChainVerificationResult(
            IsValid: firstBrokenAt == 0,
            TotalRecords: rows.Count,
            FirstBrokenAt: firstBrokenAt,
            BrokenReason: brokenReason,
            Records: records);
    }

    private static (string table, string numberCol, string dateCol) ResolveEntity(string entity) =>
        entity.ToLowerInvariant() switch
        {
            "invoice"      => ("invoices",        "invoice_number", "issued_date"),
            "journalentry" => ("journal_entries",  "entry_number",   "entry_date"),
            _ => throw new ArgumentException($"Unknown entity type for chain verification: '{entity}'.")
        };

    private sealed record ChainRow(string Id, string SequenceNumber, decimal Amount, DateTime EntityDate, string? ChainHash);
}
