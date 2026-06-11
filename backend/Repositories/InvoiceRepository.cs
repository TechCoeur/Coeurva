using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IInvoiceRepository
{
    Task<Invoice> InsertAsync(Invoice invoice, CancellationToken cancellationToken = default);
    Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task UpdateAsync(Guid id, Guid tenantId, string invoiceNumber, decimal amount, DateTimeOffset issuedDate, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class InvoiceRepository(DapperContext dapperContext, IChainHashService chainHashService, ITenantContext tenantContext) : IInvoiceRepository
{
    public async Task<Invoice> InsertAsync(Invoice invoice, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var previousHash = await connection.ExecuteScalarAsync<string?>(
            """
            SELECT chain_hash
            FROM invoices
            WHERE tenant_id = @TenantId AND is_deleted = false
            ORDER BY created_at DESC, id DESC
            LIMIT 1
            """,
            new { invoice.TenantId },
            transaction);

        var chainHash = chainHashService.ComputeHash(
            invoice.Id.ToString(),
            invoice.InvoiceNumber,
            invoice.Amount,
            invoice.IssuedDate,
            previousHash ?? ChainHashService.Genesis);

        invoice.ChainHash = chainHash;
        invoice.SubAccountId = tenantContext.ActiveSubAccountId;

        await connection.ExecuteAsync(
            """
            INSERT INTO invoices (id, tenant_id, sub_account_id, invoice_number, amount, issued_date, chain_hash, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, @SubAccountId, @InvoiceNumber, @Amount, @IssuedDate, @ChainHash, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                invoice.Id,
                invoice.TenantId,
                invoice.SubAccountId,
                invoice.InvoiceNumber,
                invoice.Amount,
                invoice.IssuedDate,
                invoice.ChainHash,
                CreatedAt = invoice.CreatedAt == default ? DateTime.UtcNow : invoice.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            },
            transaction);

        transaction.Commit();
        return invoice;
    }

    public async Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<Invoice>(
            "SELECT * FROM invoices WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
            new { Id = id, TenantId = tenantId });
    }

    public async Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var deletedFilter = includeDeleted ? string.Empty : "AND is_deleted = false";

        var sql = $"""
            SELECT * FROM invoices
            WHERE tenant_id = @TenantId {deletedFilter} {subAccountFilter}
            ORDER BY created_at DESC
            """;

        return await connection.QueryAsync<Invoice>(sql,
            new { TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId });
    }

    public async Task UpdateAsync(Guid id, Guid tenantId, string invoiceNumber, decimal amount, DateTimeOffset issuedDate, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        await connection.ExecuteAsync(
            """
            UPDATE invoices
            SET invoice_number = @InvoiceNumber, amount = @Amount, issued_date = @IssuedDate, updated_at = @UpdatedAt
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
            """,
            new { InvoiceNumber = invoiceNumber, Amount = amount, IssuedDate = issuedDate, UpdatedAt = DateTime.UtcNow, Id = id, TenantId = tenantId });
    }

    public async Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE invoices
            SET is_deleted = true, deleted_at = @DeletedAt, updated_at = @UpdatedAt
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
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
