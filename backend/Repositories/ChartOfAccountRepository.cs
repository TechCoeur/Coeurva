using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IChartOfAccountRepository
{
    Task<ChartOfAccount> InsertAsync(ChartOfAccount account, CancellationToken cancellationToken = default);
    Task<IEnumerable<ChartOfAccount>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task<IEnumerable<CoaListItem>> GetListAsync(Guid tenantId, string? type = null, bool? isActive = null, Guid? subAccountId = null, CancellationToken cancellationToken = default);
    Task<ChartOfAccount?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<ChartOfAccount?> UpdateAsync(Guid id, Guid tenantId, string? accountCode, string? accountName, bool? isActive, string? taxTreatment, CancellationToken cancellationToken = default, string? cashFlowCategory = null, bool clearCashFlowCategory = false);
    Task<bool> HasJournalLinesAsync(Guid id, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public record CoaListItem(
    Guid Id,
    string AccountCode,
    string AccountName,
    string AccountType,
    Guid? ParentId,
    bool IsSystem,
    bool IsActive,
    string TaxTreatment,
    string? CashFlowCategory,
    bool HasTransactions,
    DateTime CreatedAt);

public class ChartOfAccountRepository(DapperContext dapperContext, ITenantContext tenantContext) : IChartOfAccountRepository
{
    public async Task<ChartOfAccount> InsertAsync(ChartOfAccount account, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        account.SubAccountId = tenantContext.ActiveSubAccountId;

        await connection.ExecuteAsync(
            """
            INSERT INTO chart_of_accounts
                (id, tenant_id, sub_account_id, account_code, account_name, account_type,
                 parent_id, is_system, is_active, tax_treatment, cash_flow_category,
                 is_deleted, created_at, updated_at)
            VALUES
                (@Id, @TenantId, @SubAccountId, @AccountCode, @AccountName, @AccountType,
                 @ParentId, @IsSystem, @IsActive, @TaxTreatment, @CashFlowCategory,
                 false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                account.Id,
                account.TenantId,
                account.SubAccountId,
                account.AccountCode,
                account.AccountName,
                account.AccountType,
                account.ParentId,
                account.IsSystem,
                account.IsActive,
                account.TaxTreatment,
                account.CashFlowCategory,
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

    public async Task<IEnumerable<CoaListItem>> GetListAsync(
        Guid tenantId,
        string? type = null,
        bool? isActive = null,
        Guid? subAccountId = null,
        CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var filters = new List<string>
        {
            "coa.tenant_id = @TenantId",
            "coa.is_deleted = false"
        };

        if (type is not null)
            filters.Add("coa.account_type = @Type");

        if (isActive.HasValue)
            filters.Add("coa.is_active = @IsActive");

        if (subAccountId.HasValue)
            filters.Add("(coa.sub_account_id = @SubAccountId OR coa.sub_account_id IS NULL)");

        var where = string.Join(" AND ", filters);

        var sql = $"""
            SELECT
                coa.id,
                coa.account_code,
                coa.account_name,
                coa.account_type,
                coa.parent_id,
                coa.is_system,
                coa.is_active,
                coa.tax_treatment,
                coa.cash_flow_category,
                EXISTS(
                    SELECT 1 FROM journal_entry_lines jel
                    WHERE jel.account_id = coa.id
                ) AS has_transactions,
                coa.created_at
            FROM chart_of_accounts coa
            WHERE {where}
            ORDER BY coa.account_code
            """;

        return await connection.QueryAsync<CoaListItem>(sql, new
        {
            TenantId = tenantId,
            Type = type,
            IsActive = isActive,
            SubAccountId = subAccountId
        });
    }

    public async Task<ChartOfAccount?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<ChartOfAccount>(
            "SELECT * FROM chart_of_accounts WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
            new { Id = id, TenantId = tenantId });
    }

    public async Task<ChartOfAccount?> UpdateAsync(
        Guid id,
        Guid tenantId,
        string? accountCode,
        string? accountName,
        bool? isActive,
        string? taxTreatment,
        CancellationToken cancellationToken = default,
        string? cashFlowCategory = null,
        bool clearCashFlowCategory = false)
    {
        using var connection = dapperContext.CreateConnection();

        var setClauses = new List<string> { "updated_at = @UpdatedAt" };

        if (accountCode is not null) setClauses.Add("account_code = @AccountCode");
        if (accountName is not null) setClauses.Add("account_name = @AccountName");
        if (isActive.HasValue) setClauses.Add("is_active = @IsActive");
        if (taxTreatment is not null) setClauses.Add("tax_treatment = @TaxTreatment");
        if (cashFlowCategory is not null) setClauses.Add("cash_flow_category = @CashFlowCategory");
        else if (clearCashFlowCategory) setClauses.Add("cash_flow_category = NULL");

        var sql = $"""
            UPDATE chart_of_accounts
            SET {string.Join(", ", setClauses)}
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
            RETURNING *
            """;

        return await connection.QuerySingleOrDefaultAsync<ChartOfAccount>(sql, new
        {
            Id = id,
            TenantId = tenantId,
            AccountCode = accountCode,
            AccountName = accountName,
            IsActive = isActive,
            TaxTreatment = taxTreatment,
            CashFlowCategory = cashFlowCategory,
            UpdatedAt = DateTime.UtcNow
        });
    }

    public async Task<bool> HasJournalLinesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM journal_entry_lines WHERE account_id = @Id)",
            new { Id = id });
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

        transaction.Commit();
    }
}
