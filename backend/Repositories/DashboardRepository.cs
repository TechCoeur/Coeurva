using Coeurva.Api.DTOs.Dashboard;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IDashboardRepository
{
    Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken cancellationToken = default);
    Task<IEnumerable<ActivityItemDto>> GetActivityAsync(Guid tenantId, int limit, CancellationToken cancellationToken = default);
    Task<IEnumerable<OverdueAlertDto>> GetOverdueAsync(Guid tenantId, CancellationToken cancellationToken = default);
}

public class DashboardRepository(DapperContext dapperContext, ICurrencyService currencyService) : IDashboardRepository
{
    public async Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var monthStart = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var revenueMtdTask = connection.QueryAsync<(decimal Amount, string? Currency)>(
            """
            SELECT p.amount, NULL AS currency
            FROM payments p
            WHERE p.tenant_id = @TenantId
              AND p.is_deleted = false
              AND p.paid_at >= @MonthStart
            """,
            new { TenantId = tenantId, MonthStart = monthStart });

        var outstandingTask = connection.QueryAsync<(decimal Balance, string? Currency)>(
            """
            SELECT i.outstanding_balance, i.currency
            FROM invoices i
            WHERE i.tenant_id = @TenantId
              AND i.is_deleted = false
              AND i.status IN ('sent', 'viewed', 'overdue')
            """,
            new { TenantId = tenantId });

        var overdueTask = connection.QueryAsync<(decimal Balance, string? Currency)>(
            """
            SELECT i.outstanding_balance, i.currency
            FROM invoices i
            WHERE i.tenant_id = @TenantId
              AND i.is_deleted = false
              AND i.status = 'overdue'
            """,
            new { TenantId = tenantId });

        var overdueCountTask = connection.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*)
            FROM invoices
            WHERE tenant_id = @TenantId
              AND is_deleted = false
              AND status = 'overdue'
            """,
            new { TenantId = tenantId });

        var paidMtdTask = connection.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*)
            FROM invoices
            WHERE tenant_id = @TenantId
              AND is_deleted = false
              AND status = 'paid'
              AND updated_at >= @MonthStart
            """,
            new { TenantId = tenantId, MonthStart = monthStart });

        var clientCountTask = connection.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(DISTINCT client_id)
            FROM invoices
            WHERE tenant_id = @TenantId
              AND is_deleted = false
              AND client_id IS NOT NULL
              AND issued_date >= @MonthStart
            """,
            new { TenantId = tenantId, MonthStart = monthStart });

        await Task.WhenAll(revenueMtdTask, outstandingTask, overdueTask, overdueCountTask, paidMtdTask, clientCountTask);

        var revenueMtd = (await revenueMtdTask).Sum(r => currencyService.ToPhpCentavos(r.Amount, r.Currency));
        var outstandingRows = (await outstandingTask).ToList();
        var outstanding = outstandingRows.Sum(r => currencyService.ToPhpCentavos(r.Balance, r.Currency));
        var overdue = (await overdueTask).Sum(r => currencyService.ToPhpCentavos(r.Balance, r.Currency));

        return new DashboardSummaryDto(
            RevenueMtdCentavos: revenueMtd,
            OutstandingCentavos: outstanding,
            OverdueCentavos: overdue,
            OverdueCount: await overdueCountTask,
            PaidMtd: await paidMtdTask,
            ClientCount: await clientCountTask,
            OutstandingTotal: outstandingRows.Sum(r => r.Balance));
    }

    public async Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var since = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero)
            .AddMonths(-months + 1);

        var rows = await connection.QueryAsync<(string Month, decimal Amount, string? Currency)>(
            """
            SELECT
                TO_CHAR(DATE_TRUNC('month', paid_at), 'YYYY-MM') AS month,
                SUM(amount) AS amount,
                NULL AS currency
            FROM payments
            WHERE tenant_id = @TenantId
              AND is_deleted = false
              AND paid_at >= @Since
            GROUP BY DATE_TRUNC('month', paid_at)
            ORDER BY DATE_TRUNC('month', paid_at)
            """,
            new { TenantId = tenantId, Since = since });

        return rows.Select(r => new RevenueTrendPointDto(r.Month, currencyService.ToPhpCentavos(r.Amount, r.Currency)));
    }

    public async Task<IEnumerable<ActivityItemDto>> GetActivityAsync(Guid tenantId, int limit, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var rows = await connection.QueryAsync<(string EventType, string Description, decimal Amount, string? Currency, Guid EntityId, string EntityType, DateTimeOffset CreatedAt)>(
            """
            SELECT event_type, description, amount, currency, entity_id, entity_type, created_at
            FROM (
                SELECT
                    'invoice_' || status  AS event_type,
                    'Invoice ' || invoice_number || ' marked ' || status AS description,
                    amount,
                    currency,
                    id AS entity_id,
                    'invoice' AS entity_type,
                    updated_at AS created_at
                FROM invoices
                WHERE tenant_id = @TenantId
                  AND is_deleted = false

                UNION ALL

                SELECT
                    'payment_received'  AS event_type,
                    'Payment ' || reference_number || ' received' AS description,
                    amount,
                    NULL AS currency,
                    id AS entity_id,
                    'payment' AS entity_type,
                    paid_at AS created_at
                FROM payments
                WHERE tenant_id = @TenantId
                  AND is_deleted = false
            ) AS activity
            ORDER BY created_at DESC
            LIMIT @Limit
            """,
            new { TenantId = tenantId, Limit = limit });

        return rows.Select(r => new ActivityItemDto(r.EventType, r.Description, r.Amount, r.Currency, r.EntityId, r.EntityType, r.CreatedAt));
    }

    public async Task<IEnumerable<OverdueAlertDto>> GetOverdueAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var rows = await connection.QueryAsync<(Guid Id, string InvoiceNumber, string? FirstName, string? LastName, decimal Amount, string Currency, DateTimeOffset? DueDate)>(
            """
            SELECT
                i.id,
                i.invoice_number,
                c.first_name,
                c.last_name,
                i.outstanding_balance AS amount,
                i.currency,
                i.due_date
            FROM invoices i
            LEFT JOIN contacts c ON c.id = i.client_id AND c.is_deleted = false
            WHERE i.tenant_id = @TenantId
              AND i.is_deleted = false
              AND i.status = 'overdue'
            ORDER BY i.due_date ASC NULLS LAST
            """,
            new { TenantId = tenantId });

        var today = DateTimeOffset.UtcNow.Date;

        return rows.Select(r =>
        {
            var clientName = (r.FirstName, r.LastName) switch
            {
                (null, null) => null,
                var (f, l) => $"{f} {l}".Trim(),
            };
            var daysOverdue = r.DueDate.HasValue
                ? Math.Max(0, (today - r.DueDate.Value.UtcDateTime.Date).Days)
                : 0;
            return new OverdueAlertDto(r.Id, r.InvoiceNumber, clientName, r.Amount, r.Currency, r.DueDate, daysOverdue);
        });
    }
}
