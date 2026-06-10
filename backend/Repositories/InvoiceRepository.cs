using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IInvoiceRepository
{
    Task<Invoice> InsertAsync(Invoice invoice, CancellationToken cancellationToken = default);
}

public class InvoiceRepository(DapperContext dapperContext, IChainHashService chainHashService) : IInvoiceRepository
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
            WHERE tenant_id = @TenantId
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

        await connection.ExecuteAsync(
            """
            INSERT INTO invoices (id, tenant_id, invoice_number, amount, issued_date, chain_hash, created_at, updated_at)
            VALUES (@Id, @TenantId, @InvoiceNumber, @Amount, @IssuedDate, @ChainHash, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                invoice.Id,
                invoice.TenantId,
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
}
