using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

public interface IInvoiceNumberService
{
    Task<string> GenerateAsync(Guid tenantId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default);
}

public class InvoiceNumberService : IInvoiceNumberService
{
    public async Task<string> GenerateAsync(Guid tenantId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        return await connection.ExecuteScalarAsync<string>(
            new CommandDefinition(
                "SELECT generate_invoice_number(@TenantId)",
                new { TenantId = tenantId },
                transaction,
                cancellationToken: cancellationToken));
    }
}
