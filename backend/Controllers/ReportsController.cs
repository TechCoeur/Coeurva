using ClosedXML.Excel;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Policy = Policies.OwnerOnly)]
public class ReportsController(
    AppDbContext db,
    DapperContext dapperContext,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpGet("consolidated/pl")]
    public async Task<IActionResult> GetConsolidatedPL(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var subAccounts = await db.SubAccounts
            .Where(s => s.TenantId == tenantId)
            .OrderBy(s => s.Name)
            .Select(s => new SubAccountSummary(s.Id, s.Name))
            .ToListAsync(cancellationToken);

        var lines = await QueryPLLinesAsync(tenantId, from, to);
        var response = ConsolidatedReportPivot.Build(subAccounts, lines);
        return Ok(response);
    }

    [HttpGet("consolidated/pl/export")]
    public async Task<IActionResult> ExportConsolidatedPL(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] string format = "excel",
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var subAccounts = await db.SubAccounts
            .Where(s => s.TenantId == tenantId)
            .OrderBy(s => s.Name)
            .Select(s => new SubAccountSummary(s.Id, s.Name))
            .ToListAsync(cancellationToken);

        var lines = await QueryPLLinesAsync(tenantId, from, to);
        var report = ConsolidatedReportPivot.Build(subAccounts, lines);

        using var wb = new XLWorkbook();
        BuildSummarySheet(wb, report, from, to);
        foreach (var sub in subAccounts)
            BuildSubAccountSheet(wb, sub, report, from, to);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        var filename = $"consolidated-pl-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.xlsx";
        return File(ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            filename);
    }

    private async Task<IEnumerable<PlLineRaw>> QueryPLLinesAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QueryAsync<PlLineRaw>(
            """
            SELECT
                jel.sub_account_id   AS SubAccountId,
                coa.account_code     AS AccountCode,
                coa.account_name     AS AccountName,
                coa.account_type     AS AccountType,
                SUM(jel.debit)       AS TotalDebit,
                SUM(jel.credit)      AS TotalCredit
            FROM journal_entry_lines jel
            JOIN journal_entries je  ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = jel.chart_of_account_id
            WHERE jel.tenant_id   = @TenantId
              AND jel.is_deleted  = false
              AND je.is_deleted   = false
              AND coa.is_deleted  = false
              AND je.entry_date  >= @From
              AND je.entry_date  <= @To
              AND coa.account_type IN ('Revenue', 'COGS', 'Expense')
            GROUP BY jel.sub_account_id, coa.account_code, coa.account_name, coa.account_type
            ORDER BY coa.account_code
            """,
            new { TenantId = tenantId, From = from, To = to });
    }

    // ── Excel helpers ────────────────────────────────────────────────────────

    private static void BuildSummarySheet(
        XLWorkbook wb,
        ConsolidatedPLResponse report,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        var ws = wb.Worksheets.Add("Summary");
        var allCols = new[] { "Parent" }
            .Concat(report.SubAccounts.Select(s => s.Name))
            .ToList();
        var subIds = new[] { "" }
            .Concat(report.SubAccounts.Select(s => s.Id.ToString()))
            .ToList();

        int row = 1;
        ws.Cell(row, 1).Value = $"Consolidated P&L — {from:MMM d, yyyy} to {to:MMM d, yyyy}";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 14;
        row += 2;

        // Header row
        ws.Cell(row, 1).Value = "Account";
        for (int c = 0; c < allCols.Count; c++)
            ws.Cell(row, c + 2).Value = allCols[c];
        ws.Cell(row, allCols.Count + 2).Value = "Total";
        ws.Row(row).Style.Font.Bold = true;
        row++;

        WriteSection(ws, ref row, "Revenue", report.Rows, subIds, allCols);
        WriteSection(ws, ref row, "COGS", report.Rows, subIds, allCols);
        WriteSection(ws, ref row, "Expense", report.Rows, subIds, allCols);
        WriteNetIncome(ws, ref row, report.Rows, subIds, allCols);

        ws.Columns().AdjustToContents();
    }

    private static void BuildSubAccountSheet(
        XLWorkbook wb,
        SubAccountSummary sub,
        ConsolidatedPLResponse report,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        var ws = wb.Worksheets.Add(sub.Name[..Math.Min(sub.Name.Length, 30)]);
        var subIds = new[] { sub.Id.ToString() };
        var colNames = new[] { sub.Name }.ToList();

        int row = 1;
        ws.Cell(row, 1).Value = $"{sub.Name} — P&L — {from:MMM d, yyyy} to {to:MMM d, yyyy}";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 14;
        row += 2;

        ws.Cell(row, 1).Value = "Account";
        ws.Cell(row, 2).Value = sub.Name;
        ws.Row(row).Style.Font.Bold = true;
        row++;

        WriteSection(ws, ref row, "Revenue", report.Rows, subIds, colNames);
        WriteSection(ws, ref row, "COGS", report.Rows, subIds, colNames);
        WriteSection(ws, ref row, "Expense", report.Rows, subIds, colNames);
        WriteNetIncome(ws, ref row, report.Rows, subIds, colNames);

        ws.Columns().AdjustToContents();
    }

    private static void WriteSection(
        IXLWorksheet ws,
        ref int row,
        string accountType,
        List<ConsolidatedReportRow> rows,
        IList<string> subIds,
        IList<string> colNames)
    {
        var section = rows.Where(r => r.AccountType == accountType).ToList();
        if (section.Count == 0) return;

        ws.Cell(row, 1).Value = accountType;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Fill.BackgroundColor = XLColor.LightGray;
        row++;

        long[] subtotals = new long[subIds.Count];
        foreach (var r in section)
        {
            ws.Cell(row, 1).Value = $"  {r.AccountName} ({r.AccountCode})";
            for (int i = 0; i < subIds.Count; i++)
            {
                var amt = r.AmountsBySubAccount.GetValueOrDefault(subIds[i]);
                ws.Cell(row, i + 2).Value = amt / 100.0;
                ws.Cell(row, i + 2).Style.NumberFormat.Format = "#,##0.00";
                subtotals[i] += amt;
            }
            ws.Cell(row, subIds.Count + 2).Value = r.TotalAmount / 100.0;
            ws.Cell(row, subIds.Count + 2).Style.NumberFormat.Format = "#,##0.00";
            row++;
        }

        // Subtotal row
        ws.Cell(row, 1).Value = $"Total {accountType}";
        ws.Cell(row, 1).Style.Font.Bold = true;
        for (int i = 0; i < subIds.Count; i++)
        {
            ws.Cell(row, i + 2).Value = subtotals[i] / 100.0;
            ws.Cell(row, i + 2).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, i + 2).Style.Font.Bold = true;
        }
        ws.Cell(row, subIds.Count + 2).Value = subtotals.Sum() / 100.0;
        ws.Cell(row, subIds.Count + 2).Style.NumberFormat.Format = "#,##0.00";
        ws.Cell(row, subIds.Count + 2).Style.Font.Bold = true;
        row += 2;
    }

    private static void WriteNetIncome(
        IXLWorksheet ws,
        ref int row,
        List<ConsolidatedReportRow> rows,
        IList<string> subIds,
        IList<string> colNames)
    {
        ws.Cell(row, 1).Value = "Net Income";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Fill.BackgroundColor = XLColor.LightBlue;

        for (int i = 0; i < subIds.Count; i++)
        {
            var netIncome = rows.Sum(r => r.AmountsBySubAccount.GetValueOrDefault(subIds[i]));
            ws.Cell(row, i + 2).Value = netIncome / 100.0;
            ws.Cell(row, i + 2).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, i + 2).Style.Font.Bold = true;
        }
        var totalNet = rows.Sum(r => r.TotalAmount);
        ws.Cell(row, subIds.Count + 2).Value = totalNet / 100.0;
        ws.Cell(row, subIds.Count + 2).Style.NumberFormat.Format = "#,##0.00";
        ws.Cell(row, subIds.Count + 2).Style.Font.Bold = true;
        row++;
    }
}
