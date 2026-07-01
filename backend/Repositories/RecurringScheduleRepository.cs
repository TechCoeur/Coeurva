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
    Task AdvanceNextRunDateAsync(Guid id, DateOnly nextRunDate, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default);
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
                "SELECT * FROM recurring_schedules WHERE id = @Id AND tenant_id = @TenantId",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<RecurringSchedule>> GetAllAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<RecurringSchedule>(
            new CommandDefinition(
                "SELECT * FROM recurring_schedules WHERE tenant_id = @TenantId ORDER BY created_at DESC",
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
                WHERE id = @Id AND tenant_id = @TenantId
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
                "SELECT * FROM recurring_schedules WHERE next_run_date <= @AsOf AND status = 'active'",
                new { AsOf = asOf },
                cancellationToken: cancellationToken));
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
}
