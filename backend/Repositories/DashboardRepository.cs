using Coeurva.Api.DTOs.Dashboard;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IDashboardRepository
{
    Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken cancellationToken = default);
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

        await Task.WhenAll(revenueMtdTask, outstandingTask, overdueTask, paidMtdTask, clientCountTask);

        var revenueMtd = (await revenueMtdTask).Sum(r => currencyService.ToPhpCentavos(r.Amount, r.Currency));
        var outstanding = (await outstandingTask).Sum(r => currencyService.ToPhpCentavos(r.Balance, r.Currency));
        var overdue = (await overdueTask).Sum(r => currencyService.ToPhpCentavos(r.Balance, r.Currency));

        return new DashboardSummaryDto(
            RevenueMtdCentavos: revenueMtd,
            OutstandingCentavos: outstanding,
            OverdueCentavos: overdue,
            PaidMtd: await paidMtdTask,
            ClientCount: await clientCountTask);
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
}
