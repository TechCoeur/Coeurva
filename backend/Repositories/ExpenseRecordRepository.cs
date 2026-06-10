using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IExpenseRecordRepository
{
    Task<ExpenseRecord> InsertAsync(ExpenseRecord record, CancellationToken cancellationToken = default);
    Task<IEnumerable<ExpenseRecord>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class ExpenseRecordRepository(DapperContext dapperContext, ITenantContext tenantContext) : IExpenseRecordRepository
{
    public async Task<ExpenseRecord> InsertAsync(ExpenseRecord record, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        record.SubAccountId = tenantContext.ActiveSubAccountId;

        await connection.ExecuteAsync(
            """
            INSERT INTO expense_records (id, tenant_id, sub_account_id, description, amount, expense_date, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, @SubAccountId, @Description, @Amount, @ExpenseDate, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                record.Id,
                record.TenantId,
                record.SubAccountId,
                record.Description,
                record.Amount,
                record.ExpenseDate,
                CreatedAt = record.CreatedAt == default ? DateTime.UtcNow : record.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            });

        return record;
    }

    public async Task<IEnumerable<ExpenseRecord>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var deletedFilter = includeDeleted ? string.Empty : "AND is_deleted = false";

        var sql = $"""
            SELECT * FROM expense_records
            WHERE tenant_id = @TenantId {deletedFilter} {subAccountFilter}
            ORDER BY created_at DESC
            """;

        return await connection.QueryAsync<ExpenseRecord>(sql,
            new { TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId });
    }

    public async Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE expense_records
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
            VALUES (uuid_generate_v4(), @TenantId, @UserId, 'SOFT_DELETE', 'ExpenseRecord', @EntityId, @NewValues::jsonb, @CreatedAt)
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
