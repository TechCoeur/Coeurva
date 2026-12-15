using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services.Ai;

/// <summary>Raw rows as stored. These MAY contain PII (client names, phones, TINs, emails): only the toolbox's allow-list mapper decides what leaves.</summary>
public record AiClientRaw(string? Name, string? Phone, string? Tin, string? Email, long RevenueCentavos, int InvoiceCount);
public record AiInvoiceStatusRaw(string Status, int Count, long AmountCentavos);
public record AiArRaw(string Bucket, int Count, long AmountCentavos);
public record AiTrendRaw(string Month, long RevenueCentavos);

/// <summary>Read-only, tenant-scoped data access for the AI tools. Every method takes the tenant explicitly.</summary>
public interface IAiDataSource
{
    Task<string> GetCurrencyAsync(Guid tenantId);
    Task<IReadOnlyList<PlLineRaw>> GetPlLinesAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to);
    Task<IReadOnlyList<AiTrendRaw>> GetRevenueTrendAsync(Guid tenantId, int months);
    Task<IReadOnlyList<AiArRaw>> GetArAgingAsync(Guid tenantId, DateOnly asOf);
    Task<IReadOnlyList<AiInvoiceStatusRaw>> GetInvoiceStatusAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to);
    Task<IReadOnlyList<AiClientRaw>> GetClientRevenueAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to, int limit);
}

public class AiDataSource(DapperContext dapperContext, IDashboardRepositoryAdapter trend) : IAiDataSource
{
    public async Task<string> GetCurrencyAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.ExecuteScalarAsync<string?>("SELECT default_currency FROM public.tenants WHERE id = @Id", new { Id = tenantId }) ?? "PHP";
    }

    public async Task<IReadOnlyList<PlLineRaw>> GetPlLinesAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to) =>
        (await Services.ReportQueries.QueryPlLinesAsync(dapperContext, tenantId, from, to)).ToList();

    public Task<IReadOnlyList<AiTrendRaw>> GetRevenueTrendAsync(Guid tenantId, int months) => trend.GetAsync(tenantId, months);

    public async Task<IReadOnlyList<AiArRaw>> GetArAgingAsync(Guid tenantId, DateOnly asOf)
    {
        using var conn = dapperContext.CreateConnection();
        return (await conn.QueryAsync<AiArRaw>(
            """
            SELECT CASE
                     WHEN GREATEST(0, @AsOf::date - i.due_date::date) <= 30 THEN 'current'
                     WHEN GREATEST(0, @AsOf::date - i.due_date::date) <= 60 THEN '31-60'
                     WHEN GREATEST(0, @AsOf::date - i.due_date::date) <= 90 THEN '61-90'
                     ELSE '90+' END AS Bucket,
                   COUNT(*)::int AS Count,
                   ROUND(SUM(i.outstanding_balance * CASE WHEN i.currency = 'PHP' THEN 1 ELSE COALESCE(NULLIF(i.fx_rate_used, 0), 1) END * 100))::bigint AS AmountCentavos
            FROM invoices i
            WHERE i.tenant_id = @TenantId AND i.is_deleted = false AND i.status IN ('sent', 'viewed', 'overdue')
            GROUP BY 1
            """,
            new { TenantId = tenantId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    public async Task<IReadOnlyList<AiInvoiceStatusRaw>> GetInvoiceStatusAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to)
    {
        using var conn = dapperContext.CreateConnection();
        return (await conn.QueryAsync<AiInvoiceStatusRaw>(
            """
            SELECT i.status AS Status, COUNT(*)::int AS Count,
                   ROUND(SUM(i.amount * CASE WHEN i.currency = 'PHP' THEN 1 ELSE COALESCE(NULLIF(i.fx_rate_used, 0), 1) END * 100))::bigint AS AmountCentavos
            FROM invoices i
            WHERE i.tenant_id = @TenantId AND i.is_deleted = false AND i.issued_date >= @From AND i.issued_date <= @To
            GROUP BY i.status
            """,
            new { TenantId = tenantId, From = from, To = to })).ToList();
    }

    public async Task<IReadOnlyList<AiClientRaw>> GetClientRevenueAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to, int limit)
    {
        using var conn = dapperContext.CreateConnection();
        // Raw name/phone/tin/email are NOT selected here: the model never needs them and a query that does not read them cannot leak them.
        return (await conn.QueryAsync<AiClientRaw>(
            """
            SELECT NULL::text AS Name, NULL::text AS Phone, NULL::text AS Tin, NULL::text AS Email,
                   ROUND(SUM(i.amount * CASE WHEN i.currency = 'PHP' THEN 1 ELSE COALESCE(NULLIF(i.fx_rate_used, 0), 1) END * 100))::bigint AS RevenueCentavos,
                   COUNT(*)::int AS InvoiceCount
            FROM invoices i
            WHERE i.tenant_id = @TenantId AND i.is_deleted = false AND i.client_id IS NOT NULL
              AND i.status NOT IN ('draft', 'void', 'voided', 'cancelled')
              AND i.issued_date >= @From AND i.issued_date <= @To
            GROUP BY i.client_id
            ORDER BY RevenueCentavos DESC
            LIMIT @Limit
            """,
            new { TenantId = tenantId, From = from, To = to, Limit = limit })).ToList();
    }
}

/// <summary>Thin seam over the dashboard repository so the data source stays unit-constructible.</summary>
public interface IDashboardRepositoryAdapter
{
    Task<IReadOnlyList<AiTrendRaw>> GetAsync(Guid tenantId, int months);
}

public class DashboardRepositoryAdapter(Repositories.IDashboardRepository repository) : IDashboardRepositoryAdapter
{
    public async Task<IReadOnlyList<AiTrendRaw>> GetAsync(Guid tenantId, int months) =>
        (await repository.GetRevenueTrendAsync(tenantId, months)).Select(t => new AiTrendRaw(t.Month, t.RevenueCentavos)).ToList();
}
