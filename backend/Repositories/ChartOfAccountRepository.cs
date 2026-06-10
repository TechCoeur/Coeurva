using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IChartOfAccountRepository
{
    Task<ChartOfAccount> InsertAsync(ChartOfAccount account, CancellationToken cancellationToken = default);
    Task<IEnumerable<ChartOfAccount>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class ChartOfAccountRepository(DapperContext dapperContext, ITenantContext tenantContext) : IChartOfAccountRepository
{
    public async Task<ChartOfAccount> InsertAsync(ChartOfAccount account, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        account.SubAccountId = tenantContext.ActiveSubAccountId;

        await connection.ExecuteAsync(
            """
            INSERT INTO chart_of_accounts (id, tenant_id, sub_account_id, account_code, account_name, account_type, is_deleted, created_at, updated_at)
            VALUES (@Id, @TenantId, @SubAccountId, @AccountCode, @AccountName, @AccountType, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                account.Id,
                account.TenantId,
                account.SubAccountId,
                account.AccountCode,
                account.AccountName,
                account.AccountType,
                CreatedAt = account.CreatedAt == default ? DateTime.UtcNow : account.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            });

        return account;
    }

    public async Task<IEnumerable<ChartOfAccount>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var deletedFilter = includeDeleted ? string.Empty : "AND is_deleted = false";

        var sql = $"""
            SELECT * FROM chart_of_accounts
            WHERE tenant_id = @TenantId {deletedFilter} {subAccountFilter}
            ORDER BY account_code
            """;

        return await connection.QueryAsync<ChartOfAccount>(sql,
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
            UPDATE chart_of_accounts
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
            VALUES (uuid_generate_v4(), @TenantId, @UserId, 'SOFT_DELETE', 'ChartOfAccount', @EntityId, @NewValues::jsonb, @CreatedAt)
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
