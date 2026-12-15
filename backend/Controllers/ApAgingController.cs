using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Bills;
using ClosedXML.Excel;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>CRVA-99 AP Aging. Same bucket semantics as AR aging; the AP control account (2010) balance is returned alongside for reconciliation (AC-106-6).</summary>
[ApiController]
[Route("api/reports/ap-aging")]
[Authorize(Policy = Policies.ReportsRead)]
public class ApAgingController(DapperContext dapperContext, ITenantContext tenantContext) : ControllerBase
{
    private async Task<ApAgingResponse> BuildAsync(Guid tenantId, DateOnly asOf)
    {
        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<ApAgingRow>(
            """
            SELECT b.id AS BillId, b.vendor_id AS VendorId, v.name AS VendorName, b.bill_number AS BillNumber, b.bill_date AS BillDate, b.due_date AS DueDate,
                   b.currency AS Currency, b.total_amount - b.amount_paid AS Outstanding,
                   b.total_php_centavos - b.paid_php_centavos AS OutstandingPhpCentavos,
                   GREATEST(0, @AsOf::date - b.due_date)::int AS DaysOverdue
            FROM bills b JOIN vendors v ON v.id = b.vendor_id
            WHERE b.tenant_id = @TenantId AND b.is_deleted = false AND b.status IN ('open','partially_paid')
            """, new { TenantId = tenantId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) });

        // Credit-normal liability: credits − debits on the AP control account.
        var control = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(jel.credit_amount - jel.debit_amount), 0)::bigint
            FROM journal_entry_lines jel
            JOIN journal_entries je ON je.id = jel.journal_entry_id AND je.is_posted = true AND je.is_deleted = false AND je.entry_date <= @AsOf
            JOIN chart_of_accounts coa ON coa.id = COALESCE(jel.chart_of_account_id, jel.account_id)
            WHERE je.tenant_id = @TenantId AND coa.tenant_id = @TenantId AND coa.account_code = '2010' AND jel.is_deleted = false
            """, new { TenantId = tenantId, AsOf = asOf.ToDateTime(TimeOnly.MinValue) });
        return ApAgingBuilder.Build(rows, asOf, control);
    }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateOnly? asOf = null)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        return Ok(await BuildAsync(tenantId, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] DateOnly? asOf = null)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var date = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var report = await BuildAsync(tenantId, date);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("AP Aging");
        ws.Cell(1, 1).Value = $"AP Aging — As of {date:MMM d, yyyy}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        string[] head = ["Vendor", "Bill", "Due date", "Days overdue", "Bucket", "Outstanding (PHP)"];
        for (var i = 0; i < head.Length; i++) { ws.Cell(3, i + 1).Value = head[i]; ws.Cell(3, i + 1).Style.Font.Bold = true; }
        var row = 4;
        foreach (var v in report.Vendors)
            foreach (var b in v.Bills)
            {
                ws.Cell(row, 1).Value = v.VendorName; ws.Cell(row, 2).Value = b.BillNumber; ws.Cell(row, 3).Value = b.DueDate.ToString("yyyy-MM-dd");
                ws.Cell(row, 4).Value = b.DaysOverdue; ws.Cell(row, 5).Value = b.Bucket;
                ws.Cell(row, 6).Value = b.OutstandingPhpCentavos / 100.0; ws.Cell(row, 6).Style.NumberFormat.Format = "₱#,##0.00";
                row++;
            }
        ws.Cell(row + 1, 5).Value = "Total"; ws.Cell(row + 1, 5).Style.Font.Bold = true;
        ws.Cell(row + 1, 6).Value = report.Totals.TotalCentavos / 100.0; ws.Cell(row + 1, 6).Style.NumberFormat.Format = "₱#,##0.00";
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"ap-aging-{date:yyyy-MM-dd}.xlsx");
    }
}
