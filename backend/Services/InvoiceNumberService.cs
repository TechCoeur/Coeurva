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
        var year = DateTime.UtcNow.Year;

        var lastNumber = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
                INSERT INTO invoice_sequences (tenant_id, year, last_number)
                VALUES (@TenantId, @Year, 1)
                ON CONFLICT (tenant_id, year)
                DO UPDATE SET last_number = invoice_sequences.last_number + 1
                RETURNING last_number
                """,
                new { TenantId = tenantId, Year = year },
                transaction,
                cancellationToken: cancellationToken));

        return $"INV-{year}-{lastNumber:D4}";
    }
}
