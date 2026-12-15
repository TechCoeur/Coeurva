using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Repositories;

public interface IRecurringScheduleRepository
{
    Task<RecurringSchedule> InsertAsync(RecurringSchedule schedule, CancellationToken cancellationToken = default);
    Task<RecurringSchedule?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<RecurringSchedule>> GetAllAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, Guid tenantId, string? status, string? frequency, CancellationToken cancellationToken = default);
    Task<IEnumerable<RecurringSchedule>> GetDueAsync(DateOnly asOf, CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks one due schedule (<c>FOR UPDATE SKIP LOCKED</c>) for the caller's transaction. Returns null when another
    /// worker holds it, or when it already ran / was paused / deleted since <paramref name="expectedNextRunDate"/> was read (CRVA-89).
    /// </summary>
    Task<RecurringSchedule?> ClaimDueAsync(Guid id, DateOnly expectedNextRunDate, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default);
    Task AdvanceNextRunDateAsync(Guid id, DateOnly nextRunDate, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default);
    Task<bool> SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
}

public class RecurringScheduleRepository(DapperContext dapperContext) : IRecurringScheduleRepository
{
    public async Task<RecurringSchedule> InsertAsync(RecurringSchedule schedule, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var now = DateTimeOffset.UtcNow;

        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO recurring_schedules (
                    id, tenant_id, template_invoice_id, frequency, next_run_date, status, created_at, updated_at)
                VALUES (
                    @Id, @TenantId, @TemplateInvoiceId, @Frequency, @NextRunDate, @Status, @CreatedAt, @UpdatedAt)
                """,
                new
                {
                    schedule.Id,
                    schedule.TenantId,
                    schedule.TemplateInvoiceId,
                    schedule.Frequency,
                    schedule.NextRunDate,
                    schedule.Status,
                    CreatedAt = now,
                    UpdatedAt = now
                },
                cancellationToken: cancellationToken));

        schedule.CreatedAt = now;
        schedule.UpdatedAt = now;
        return schedule;
    }

    public async Task<RecurringSchedule?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<RecurringSchedule>(
            new CommandDefinition(
                "SELECT * FROM recurring_schedules WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<RecurringSchedule>> GetAllAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<RecurringSchedule>(
            new CommandDefinition(
                "SELECT * FROM recurring_schedules WHERE tenant_id = @TenantId AND is_deleted = false ORDER BY created_at DESC",
                new { TenantId = tenantId },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateAsync(Guid id, Guid tenantId, string? status, string? frequency, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE recurring_schedules
                SET status = COALESCE(@Status, status),
                    frequency = COALESCE(@Frequency, frequency),
                    updated_at = NOW()
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId, Status = status, Frequency = frequency },
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task<IEnumerable<RecurringSchedule>> GetDueAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<RecurringSchedule>(
            new CommandDefinition(
                "SELECT * FROM recurring_schedules WHERE next_run_date <= @AsOf AND status = 'active' AND is_deleted = false",
                new { AsOf = asOf },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE recurring_schedules
                SET is_deleted = true, deleted_at = @DeletedAt, deleted_by = @DeletedBy, updated_at = @DeletedAt
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId, DeletedBy = deletedBy, DeletedAt = DateTimeOffset.UtcNow },
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task AdvanceNextRunDateAsync(Guid id, DateOnly nextRunDate, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        await connection.ExecuteAsync(
            new CommandDefinition(
                "UPDATE recurring_schedules SET next_run_date = @NextRunDate, updated_at = NOW() WHERE id = @Id",
                new { Id = id, NextRunDate = nextRunDate },
                transaction,
                cancellationToken: cancellationToken));
    }

    public async Task<RecurringSchedule?> ClaimDueAsync(Guid id, DateOnly expectedNextRunDate, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        return await connection.QuerySingleOrDefaultAsync<RecurringSchedule>(
            new CommandDefinition(
                """
                SELECT * FROM recurring_schedules
                WHERE id = @Id AND next_run_date = @Expected AND status = 'active' AND is_deleted = false
                FOR UPDATE SKIP LOCKED
                """,
                new { Id = id, Expected = expectedNextRunDate },
                transaction,
                cancellationToken: cancellationToken));
    }
}
