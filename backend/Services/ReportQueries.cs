using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

/// <summary>Ledger queries shared by the Reports API and the AI tool layer, so both always produce identical figures.</summary>
public static class ReportQueries
{
    public static async Task<IEnumerable<PlLineRaw>> QueryPlLinesAsync(DapperContext dapperContext, Guid tenantId, DateTimeOffset from, DateTimeOffset to)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QueryAsync<PlLineRaw>(
            """
            SELECT
                COALESCE(jel.sub_account_id, je.sub_account_id) AS SubAccountId,
                coa.account_code     AS AccountCode,
                coa.account_name     AS AccountName,
                CASE lower(coa.account_type)
                    WHEN 'revenue' THEN 'Revenue'
                    WHEN 'cogs'    THEN 'COGS'
                    WHEN 'expense' THEN 'Expense'
                END AS AccountType,
                -- Ledger-posted lines (auto-journal, FX) store centavos in debit_amount/credit_amount and leave the
                -- legacy debit/credit (pesos) at 0, so both are summed, in pesos.
                SUM(jel.debit  + jel.debit_amount  / 100.0) AS TotalDebit,
                SUM(jel.credit + jel.credit_amount / 100.0) AS TotalCredit
            FROM journal_entry_lines jel
            JOIN journal_entries je  ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = jel.chart_of_account_id
            WHERE jel.tenant_id   = @TenantId
              AND jel.is_deleted  = false
              AND je.is_deleted   = false
              AND coa.is_deleted  = false
              AND je.entry_date  >= @From
              AND je.entry_date  <= @To
              AND lower(coa.account_type) IN ('revenue', 'cogs', 'expense')
            GROUP BY COALESCE(jel.sub_account_id, je.sub_account_id), coa.account_code, coa.account_name, coa.account_type
            ORDER BY coa.account_code
            """,
            new { TenantId = tenantId, From = from, To = to });
    }
}
