using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IReminderRuleRepository
{
    Task<ReminderRule> InsertAsync(ReminderRule rule, CancellationToken cancellationToken = default);
    Task<ReminderRule?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<ReminderRule>> GetAllAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, Guid tenantId, int? daysOffset, bool? isEnabled, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<ReminderRule>> GetAllEnabledAsync(CancellationToken cancellationToken = default);
    Task<bool> HasBeenSentAsync(Guid invoiceId, Guid ruleId, CancellationToken cancellationToken = default);
    Task LogSentAsync(Guid invoiceId, Guid ruleId, CancellationToken cancellationToken = default);
}

public class ReminderRuleRepository(DapperContext dapperContext) : IReminderRuleRepository
{
    public async Task<ReminderRule> InsertAsync(ReminderRule rule, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var now = DateTimeOffset.UtcNow;

        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO reminder_rules (id, tenant_id, days_offset, is_enabled, created_at, updated_at)
                VALUES (@Id, @TenantId, @DaysOffset, @IsEnabled, @CreatedAt, @UpdatedAt)
                """,
                new
                {
                    rule.Id,
                    rule.TenantId,
                    rule.DaysOffset,
                    rule.IsEnabled,
                    CreatedAt = now,
                    UpdatedAt = now
                },
                cancellationToken: cancellationToken));

        rule.CreatedAt = now;
        rule.UpdatedAt = now;
        return rule;
    }

    public async Task<ReminderRule?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<ReminderRule>(
            new CommandDefinition(
                "SELECT * FROM reminder_rules WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<ReminderRule>> GetAllAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<ReminderRule>(
            new CommandDefinition(
                "SELECT * FROM reminder_rules WHERE tenant_id = @TenantId AND is_deleted = false ORDER BY days_offset",
                new { TenantId = tenantId },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateAsync(Guid id, Guid tenantId, int? daysOffset, bool? isEnabled, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE reminder_rules
                SET days_offset = COALESCE(@DaysOffset, days_offset),
                    is_enabled = COALESCE(@IsEnabled, is_enabled),
                    updated_at = NOW()
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId, DaysOffset = daysOffset, IsEnabled = isEnabled },
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task<bool> RemoveAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE reminder_rules
                SET is_deleted = true, updated_at = NOW()
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task<IEnumerable<ReminderRule>> GetAllEnabledAsync(CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<ReminderRule>(
            new CommandDefinition(
                "SELECT * FROM reminder_rules WHERE is_enabled = true AND is_deleted = false",
                cancellationToken: cancellationToken));
    }

    public async Task<bool> HasBeenSentAsync(Guid invoiceId, Guid ruleId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var count = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(1) FROM reminder_log WHERE invoice_id = @InvoiceId AND rule_id = @RuleId",
                new { InvoiceId = invoiceId, RuleId = ruleId },
                cancellationToken: cancellationToken));

        return count > 0;
    }

    public async Task LogSentAsync(Guid invoiceId, Guid ruleId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO reminder_log (id, invoice_id, rule_id, sent_at)
                VALUES (@Id, @InvoiceId, @RuleId, @SentAt)
                ON CONFLICT (invoice_id, rule_id) DO NOTHING
                """,
                new { Id = Guid.NewGuid(), InvoiceId = invoiceId, RuleId = ruleId, SentAt = DateTimeOffset.UtcNow },
                cancellationToken: cancellationToken));
    }
}
