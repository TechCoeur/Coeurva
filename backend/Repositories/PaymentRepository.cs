using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IPaymentRepository
{
    Task<Payment> InsertAsync(Payment payment, CancellationToken cancellationToken = default);
    Task<IEnumerable<Payment>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class PaymentRepository(DapperContext dapperContext) : IPaymentRepository
{
    public async Task<Payment> InsertAsync(Payment payment, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        await connection.ExecuteAsync(
            """
            INSERT INTO payments (id, tenant_id, reference_number, amount, paid_at, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, @ReferenceNumber, @Amount, @PaidAt, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                payment.Id,
                payment.TenantId,
                payment.ReferenceNumber,
                payment.Amount,
                payment.PaidAt,
                CreatedAt = payment.CreatedAt == default ? DateTime.UtcNow : payment.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            });

        return payment;
    }

    public async Task<IEnumerable<Payment>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var sql = includeDeleted
            ? "SELECT * FROM payments WHERE tenant_id = @TenantId ORDER BY created_at DESC"
            : "SELECT * FROM payments WHERE tenant_id = @TenantId AND is_deleted = false ORDER BY created_at DESC";

        return await connection.QueryAsync<Payment>(sql, new { TenantId = tenantId });
    }

    public async Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE payments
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

        await connection.ExecuteAsync(
            """
            INSERT INTO audit_logs (id, tenant_id, user_id, action, entity_name, entity_id, new_values, created_at)
            VALUES (uuid_generate_v4(), @TenantId, @UserId, 'SOFT_DELETE', 'Payment', @EntityId, @NewValues::jsonb, @CreatedAt)
            """,
            new
            {
                TenantId = tenantId,
                UserId = deletedBy,
                EntityId = id.ToString(),
                NewValues = $"{{\"deleted_by\":\"{deletedBy}\",\"deleted_at\":\"{now:O}\"}}",
                CreatedAt = now
            },
            transaction);

        transaction.Commit();
    }
}
