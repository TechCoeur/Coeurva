using ClosedXML.Excel;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using QuestPDF.Fluent;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Policy = Policies.ReportsRead)]
public class ReportsController(
    AppDbContext db,
    DapperContext dapperContext,
    ITenantContext tenantContext,
    ICurrencyService currencyService,
    IFxGainLossService fxGainLossService,
    IEmailService emailService) : ControllerBase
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
        var foreign = await QueryPLForeignLinesAsync(tenantId, from, to);
        var response = ConsolidatedReportPivot.Build(subAccounts, lines) with
        {
            ForeignDetails = ConsolidatedReportPivot.BuildForeignDetails(foreign)
        };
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
        var foreign = await QueryPLForeignLinesAsync(tenantId, from, to);
        var report = ConsolidatedReportPivot.Build(subAccounts, lines) with
        {
            ForeignDetails = ConsolidatedReportPivot.BuildForeignDetails(foreign)
        };

        using var wb = new XLWorkbook();
        BuildSummarySheet(wb, report, from, to);
        foreach (var sub in subAccounts)
            BuildSubAccountSheet(wb, sub, report, from, to);
        BuildFxDetailSheet(wb, report);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        var filename = $"consolidated-pl-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.xlsx";
        return File(ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            filename);
    }

    // ── Profit & Loss (single scope, with previous-period comparison) ─────────
    //
    // Decision (CRVA-93): the consolidated endpoint returns a per-sub-account pivot without a comparison
    // period, so a thin endpoint reusing the same ledger query (QueryPLLinesAsync) builds the statement via the
    // pure ProfitAndLossCalculator. Period bounds are inclusive on both ends (entry_date >= from AND <= to).

    [HttpGet("profit-and-loss")]
    public async Task<IActionResult> GetProfitAndLoss(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] DateTimeOffset? compareFrom = null,
        [FromQuery] DateTimeOffset? compareTo = null,
        [FromQuery] Guid? subAccountId = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();
        if (to < from)
            return BadRequest(new { error = "'to' must not be before 'from'." });

        var report = await BuildProfitAndLossAsync(tenantId, from, to, compareFrom, compareTo, subAccountId, cancellationToken);
        return Ok(report);
    }

    [HttpGet("profit-and-loss/export")]
    public async Task<IActionResult> ExportProfitAndLoss(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] DateTimeOffset? compareFrom = null,
        [FromQuery] DateTimeOffset? compareTo = null,
        [FromQuery] Guid? subAccountId = null,
        [FromQuery] string format = "pdf",
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();
        if (to < from)
            return BadRequest(new { error = "'to' must not be before 'from'." });

        var report = await BuildProfitAndLossAsync(tenantId, from, to, compareFrom, compareTo, subAccountId, cancellationToken);
        var tenantName = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(cancellationToken) ?? "";
        var stem = $"profit-and-loss-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}";

        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            using var wb = new XLWorkbook();
            ProfitAndLossExport.BuildWorkbook(wb, report, tenantName);
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return File(ms.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stem + ".xlsx");
        }

        var pdf = new ProfitAndLossDocument(report, tenantName).GeneratePdf();
        return File(pdf, "application/pdf", stem + ".pdf");
    }

    private async Task<ProfitAndLossResponse> BuildProfitAndLossAsync(
        Guid tenantId, DateTimeOffset from, DateTimeOffset to,
        DateTimeOffset? compareFrom, DateTimeOffset? compareTo, Guid? subAccountId,
        CancellationToken cancellationToken)
    {
        var (prevFrom, prevTo) = compareFrom is { } cf && compareTo is { } ct
            ? (cf, ct)
            : ProfitAndLossCalculator.PreviousPeriod(from, to);

        var currency = await db.Tenants.Where(t => t.Id == tenantId)
            .Select(t => t.DefaultCurrency).FirstOrDefaultAsync(cancellationToken) ?? "PHP";

        var current = await QueryPLLinesAsync(tenantId, from, to);
        var previous = await QueryPLLinesAsync(tenantId, prevFrom, prevTo);

        return ProfitAndLossCalculator.Build(current, previous, from, to, prevFrom, prevTo, currency, subAccountId);
    }

    // ── Balance Sheet ────────────────────────────────────────────────────────

    [HttpGet("balance-sheet")]
    public async Task<IActionResult> GetBalanceSheet(
        [FromQuery] DateOnly? asOf = null,
        [FromQuery] DateOnly? compareTo = null,
        [FromQuery] Guid? subAccountId = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        return Ok(await BuildBalanceSheetAsync(tenantId, asOf, compareTo, subAccountId, cancellationToken));
    }

    [HttpGet("balance-sheet/export")]
    public async Task<IActionResult> ExportBalanceSheet(
        [FromQuery] DateOnly? asOf = null,
        [FromQuery] DateOnly? compareTo = null,
        [FromQuery] Guid? subAccountId = null,
        [FromQuery] string format = "excel",
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var report = await BuildBalanceSheetAsync(tenantId, asOf, compareTo, subAccountId, cancellationToken);
        var tenantName = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(cancellationToken) ?? "";
        var stem = $"balance-sheet-{report.AsOf:yyyy-MM-dd}";

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
            return File(new BalanceSheetDocument(report, tenantName).GeneratePdf(), "application/pdf", stem + ".pdf");

        using var wb = new XLWorkbook();
        BalanceSheetExport.BuildWorkbook(wb, report, tenantName);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stem + ".xlsx");
    }

    private async Task<BalanceSheetResponse> BuildBalanceSheetAsync(
        Guid tenantId, DateOnly? asOf, DateOnly? compareTo, Guid? subAccountId, CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.Where(t => t.Id == tenantId)
            .Select(t => new { t.DefaultCurrency, t.Timezone }).FirstOrDefaultAsync(cancellationToken);

        var asOfDate = asOf ?? TodayIn(tenant?.Timezone);
        var current = await QueryBalancesAsync(tenantId, asOfDate, subAccountId);
        var comparison = compareTo is { } c ? await QueryBalancesAsync(tenantId, c, subAccountId) : null;

        return BalanceSheetCalculator.Build(
            current, comparison, asOfDate, compareTo, tenant?.DefaultCurrency ?? "PHP", DateTimeOffset.UtcNow);
    }

    private static DateOnly TodayIn(string? timezone)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timezone) ? "Asia/Manila" : timezone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz));
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(DateTime.UtcNow);
        }
    }

    /// <summary>Posted, non-deleted lines with entry_date up to and including the as-of day. Prior* = before the fiscal-year start.</summary>
    private async Task<IEnumerable<LedgerBalanceRaw>> QueryBalancesAsync(Guid tenantId, DateOnly asOf, Guid? subAccountId)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QueryAsync<LedgerBalanceRaw>(
            """
            SELECT
                coa.id           AS AccountId,
                coa.account_code AS AccountCode,
                coa.account_name AS AccountName,
                lower(coa.account_type) AS AccountType,
                COALESCE(ROUND(SUM(jel.debit  * 100 + jel.debit_amount)), 0)::bigint  AS DebitCentavos,
                COALESCE(ROUND(SUM(jel.credit * 100 + jel.credit_amount)), 0)::bigint AS CreditCentavos,
                COALESCE(ROUND(SUM(jel.debit  * 100 + jel.debit_amount)  FILTER (WHERE je.entry_date <  @FiscalStart)), 0)::bigint AS PriorDebitCentavos,
                COALESCE(ROUND(SUM(jel.credit * 100 + jel.credit_amount) FILTER (WHERE je.entry_date <  @FiscalStart)), 0)::bigint AS PriorCreditCentavos
            FROM journal_entry_lines jel
            JOIN journal_entries je    ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = COALESCE(jel.chart_of_account_id, jel.account_id)
            WHERE jel.tenant_id  = @TenantId
              AND je.tenant_id   = @TenantId
              AND coa.tenant_id  = @TenantId
              AND je.is_posted   = true
              AND je.is_deleted  = false
              AND jel.is_deleted = false
              AND coa.is_deleted = false
              AND je.entry_date  < @AsOfExclusive
              AND (@SubAccountId::uuid IS NULL OR COALESCE(jel.sub_account_id, je.sub_account_id) = @SubAccountId::uuid)
            GROUP BY coa.id, coa.account_code, coa.account_name, coa.account_type
            ORDER BY coa.account_code
            """,
            new
            {
                TenantId = tenantId,
                AsOfExclusive = asOf.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                FiscalStart = BalanceSheetCalculator.FiscalYearStart(asOf).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                SubAccountId = subAccountId,
            });
    }

    // ── Cash Flow ────────────────────────────────────────────────────────────

    [HttpGet("cash-flow")]
    public async Task<IActionResult> GetCashFlow(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? subAccountId = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();
        if (from > to)
            return UnprocessableEntity(new { error = "'from' must not be after 'to'." });

        return Ok(await BuildCashFlowAsync(tenantId, from, to, subAccountId, cancellationToken));
    }

    [HttpGet("cash-flow/export")]
    public async Task<IActionResult> ExportCashFlow(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? subAccountId = null,
        [FromQuery] string format = "excel",
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();
        if (from > to)
            return UnprocessableEntity(new { error = "'from' must not be after 'to'." });

        var report = await BuildCashFlowAsync(tenantId, from, to, subAccountId, cancellationToken);
        var tenantName = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(cancellationToken) ?? "";
        var stem = $"cash-flow-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}";

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
            return File(new CashFlowDocument(report, tenantName).GeneratePdf(), "application/pdf", stem + ".pdf");

        using var wb = new XLWorkbook();
        CashFlowExport.BuildWorkbook(wb, report, tenantName);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stem + ".xlsx");
    }

    private async Task<CashFlowResponse> BuildCashFlowAsync(
        Guid tenantId, DateOnly from, DateOnly to, Guid? subAccountId, CancellationToken cancellationToken)
    {
        var currency = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.DefaultCurrency)
            .FirstOrDefaultAsync(cancellationToken) ?? "PHP";

        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<CashFlowRaw>(
            """
            SELECT
                coa.id           AS AccountId,
                coa.account_code AS AccountCode,
                coa.account_name AS AccountName,
                lower(coa.account_type) AS AccountType,
                coa.cash_flow_category  AS Category,
                COALESCE(ROUND(SUM(jel.debit  * 100 + jel.debit_amount)  FILTER (WHERE je.entry_date <  @From)), 0)::bigint AS OpeningDebitCentavos,
                COALESCE(ROUND(SUM(jel.credit * 100 + jel.credit_amount) FILTER (WHERE je.entry_date <  @From)), 0)::bigint AS OpeningCreditCentavos,
                COALESCE(ROUND(SUM(jel.debit  * 100 + jel.debit_amount)  FILTER (WHERE je.entry_date >= @From)), 0)::bigint AS MovementDebitCentavos,
                COALESCE(ROUND(SUM(jel.credit * 100 + jel.credit_amount) FILTER (WHERE je.entry_date >= @From)), 0)::bigint AS MovementCreditCentavos
            FROM journal_entry_lines jel
            JOIN journal_entries je    ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = COALESCE(jel.chart_of_account_id, jel.account_id)
            WHERE jel.tenant_id  = @TenantId
              AND je.tenant_id   = @TenantId
              AND coa.tenant_id  = @TenantId
              AND je.is_posted   = true
              AND je.is_deleted  = false
              AND jel.is_deleted = false
              AND coa.is_deleted = false
              AND je.entry_date  < @ToExclusive
              AND (@SubAccountId::uuid IS NULL OR COALESCE(jel.sub_account_id, je.sub_account_id) = @SubAccountId::uuid)
            GROUP BY coa.id, coa.account_code, coa.account_name, coa.account_type, coa.cash_flow_category
            ORDER BY coa.account_code
            """,
            new
            {
                TenantId = tenantId,
                From = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                ToExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                SubAccountId = subAccountId,
            });

        return CashFlowCalculator.Build(rows, from, to, currency, DateTimeOffset.UtcNow);
    }

    // ── AR Aging ─────────────────────────────────────────────────────────────

    [HttpGet("ar-aging")]
    public async Task<IActionResult> GetArAging(
        [FromQuery] DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var asOfDate = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);

        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<ArAgingRaw>(
            """
            SELECT
                i.id            AS InvoiceId,
                i.invoice_number AS InvoiceNumber,
                TRIM(COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name)) AS ClientName,
                i.issued_date   AS IssuedDate,
                i.due_date      AS DueDate,
                i.currency      AS Currency,
                i.outstanding_balance AS Amount,
                i.fx_rate_used  AS FxRateUsed,
                GREATEST(0, @AsOf::date - i.due_date::date) AS DaysOverdue
            FROM invoices i
            LEFT JOIN contacts c ON c.id = i.client_id AND c.is_deleted = false
            WHERE i.tenant_id = @TenantId
              AND i.is_deleted = false
              AND i.status IN ('sent', 'viewed', 'overdue')
            ORDER BY i.due_date ASC NULLS LAST
            """,
            new { TenantId = tenantId, AsOf = asOfDate.ToString("yyyy-MM-dd") });

        var latestRates = await currencyService.GetLatestRatesAsync();

        var items = rows.Select(r =>
        {
            // Foreign invoices carry the rate they were booked at; PHP equivalent uses it, and
            // the unrealized FX is the move from that rate to today's rate (never posted to the ledger).
            var isForeign = !string.Equals(r.Currency, "PHP", StringComparison.OrdinalIgnoreCase) && r.FxRateUsed is > 0;
            var phpCentavos = isForeign
                ? (long)Math.Round(r.Amount * r.FxRateUsed!.Value * 100, MidpointRounding.AwayFromZero)
                : currencyService.ToPhpCentavos(r.Amount, r.Currency);

            long gain = 0, loss = 0;
            if (isForeign && latestRates.TryGetValue(r.Currency, out var currentRate))
            {
                var probe = new Entities.Invoice
                {
                    Currency = r.Currency, FxRateUsed = r.FxRateUsed, OutstandingBalance = r.Amount
                };
                (gain, loss) = fxGainLossService.CalculateUnrealizedFx(probe, currentRate);
            }

            var bucket = ArAgingBuckets.Classify(r.DaysOverdue);
            return new ArAgingItem(
                r.InvoiceId, r.InvoiceNumber, r.ClientName,
                AsUtc(r.IssuedDate), r.DueDate is { } due ? AsUtc(due) : null, r.Currency, r.Amount,
                phpCentavos, r.DaysOverdue, bucket,
                isForeign ? r.FxRateUsed : null, gain, loss);
        }).ToList();

        var summary = ArAgingBuckets.ComputeSummary(items);

        return Ok(new ArAgingResponse(
            summary, items,
            items.Sum(i => i.UnrealizedGainCentavos),
            items.Sum(i => i.UnrealizedLossCentavos)));
    }

    [HttpGet("ar-aging/export")]
    public async Task<IActionResult> ExportArAging(
        [FromQuery] DateOnly? asOf = null,
        [FromQuery] string format = "excel",
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var result = await GetArAging(asOf, cancellationToken);
        if (result is not OkObjectResult { Value: ArAgingResponse report })
            return result;

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("AR Aging");

        var asOfDate = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);

        ws.Cell(1, 1).Value = $"AR Aging Report — As of {asOfDate:MMM d, yyyy}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;

        // Summary block
        ws.Cell(3, 1).Value = "Summary";
        ws.Cell(3, 1).Style.Font.Bold = true;
        var summaryLabels = new[] { "Current (0–30d)", "31–60 Days", "61–90 Days", "90+ Days" };
        var summaryValues = new[] {
            report.Summary.CurrentCentavos,
            report.Summary.Days31_60Centavos,
            report.Summary.Days61_90Centavos,
            report.Summary.Days90PlusCentavos,
        };
        for (int i = 0; i < summaryLabels.Length; i++)
        {
            ws.Cell(4, i + 1).Value = summaryLabels[i];
            ws.Cell(4, i + 1).Style.Font.Bold = true;
            ws.Cell(5, i + 1).Value = summaryValues[i] / 100.0;
            ws.Cell(5, i + 1).Style.NumberFormat.Format = "₱#,##0.00";
        }

        // Detail header
        int row = 7;
        var headers = new[] { "Client", "Invoice #", "Issue Date", "Due Date", "Original Currency", "Original Amount", "PHP Equivalent", "Days Overdue", "Bucket", "FX Rate", "Note" };
        for (int c = 0; c < headers.Length; c++)
        {
            ws.Cell(row, c + 1).Value = headers[c];
            ws.Cell(row, c + 1).Style.Font.Bold = true;
        }
        row++;

        foreach (var item in report.Items)
        {
            ws.Cell(row, 1).Value = item.ClientName ?? "—";
            ws.Cell(row, 2).Value = item.InvoiceNumber;
            ws.Cell(row, 3).Value = item.IssuedDate.ToString("yyyy-MM-dd");
            ws.Cell(row, 4).Value = item.DueDate?.ToString("yyyy-MM-dd") ?? "—";
            ws.Cell(row, 5).Value = item.Currency;
            ws.Cell(row, 6).Value = (double)item.Amount;
            ws.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 7).Value = item.PhpEquivalentCentavos / 100.0;
            ws.Cell(row, 7).Style.NumberFormat.Format = "₱#,##0.00";
            ws.Cell(row, 8).Value = item.DaysOverdue;
            ws.Cell(row, 9).Value = item.Bucket;
            if (item.FxRateUsed is { } fxRate)
            {
                ws.Cell(row, 10).Value = (double)fxRate;
                ws.Cell(row, 10).Style.NumberFormat.Format = "#,##0.0000";
            }
            if (item.UnrealizedGainCentavos > 0)
                ws.Cell(row, 11).Value = $"Unrealized FX gain ₱{item.UnrealizedGainCentavos / 100.0:N2}";
            else if (item.UnrealizedLossCentavos > 0)
                ws.Cell(row, 11).Value = $"Unrealized FX loss ₱{item.UnrealizedLossCentavos / 100.0:N2}";
            row++;
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        var filename = $"ar-aging-{asOfDate:yyyy-MM-dd}.xlsx";
        return File(ms.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            filename);
    }

    // Sends email to clients — stays owner-only even though report reads are open to Accountant/Viewer.
    [Authorize(Policy = Policies.OwnerOnly)]
    [HttpPost("ar-aging/remind")]
    public async Task<IActionResult> SendReminders(
        [FromBody] BulkRemindRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        if (request.InvoiceIds.Count == 0)
            return BadRequest("No invoice IDs provided.");

        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<(Guid Id, string InvoiceNumber, string? ClientName, string? ClientEmail, decimal Amount, string Currency, DateTimeOffset? DueDate)>(
            """
            SELECT
                i.id,
                i.invoice_number,
                TRIM(COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name)) AS client_name,
                c.email AS client_email,
                i.outstanding_balance AS amount,
                i.currency,
                i.due_date
            FROM invoices i
            LEFT JOIN contacts c ON c.id = i.client_id AND c.is_deleted = false
            WHERE i.tenant_id = @TenantId
              AND i.is_deleted = false
              AND i.id = ANY(@Ids)
            """,
            new { TenantId = tenantId, Ids = request.InvoiceIds.ToArray() });

        int sent = 0;
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.ClientEmail)) continue;

            var dueDateStr = r.DueDate.HasValue
                ? r.DueDate.Value.ToString("MMMM d, yyyy")
                : "N/A";

            await emailService.SendAsync(new EmailMessage(
                To: r.ClientEmail,
                Subject: $"Payment Reminder: Invoice {r.InvoiceNumber}",
                HtmlBody: $"""
                    <p>Dear {r.ClientName ?? "Valued Client"},</p>
                    <p>This is a friendly reminder that invoice <strong>{r.InvoiceNumber}</strong>
                    for <strong>{r.Currency} {r.Amount:N2}</strong> was due on <strong>{dueDateStr}</strong>
                    and remains outstanding.</p>
                    <p>Please arrange payment at your earliest convenience.</p>
                    <p>Thank you.</p>
                    """), cancellationToken);
            sent++;
        }

        return Ok(new { sent });
    }

    /// <summary>Row as the database returns it (timestamps arrive as DateTime, which a positional record can't take as DateTimeOffset).</summary>
    private sealed class ArAgingRaw
    {
        public Guid InvoiceId { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public string? ClientName { get; set; }
        public DateTime IssuedDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string Currency { get; set; } = "PHP";
        public decimal Amount { get; set; }
        public decimal? FxRateUsed { get; set; }
        public int DaysOverdue { get; set; }
    }

    private static DateTimeOffset AsUtc(DateTime d) => new(DateTime.SpecifyKind(d, DateTimeKind.Utc));

    // ── Consolidated P&L ─────────────────────────────────────────────────────

    private async Task<IEnumerable<PlLineRaw>> QueryPLLinesAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to)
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

    /// <summary>
    /// P&amp;L lines that originate from foreign-currency invoices (journal entry → invoice), with the
    /// original-currency amount recovered as PHP ÷ the rate the invoice was booked at.
    /// </summary>
    private async Task<IEnumerable<PlForeignLineRaw>> QueryPLForeignLinesAsync(Guid tenantId, DateTimeOffset from, DateTimeOffset to)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QueryAsync<PlForeignLineRaw>(
            """
            SELECT
                coa.account_code     AS AccountCode,
                coa.account_name     AS AccountName,
                CASE lower(coa.account_type)
                    WHEN 'revenue' THEN 'Revenue'
                    WHEN 'cogs'    THEN 'COGS'
                    WHEN 'expense' THEN 'Expense'
                END AS AccountType,
                i.currency           AS Currency,
                SUM(jel.debit  + jel.debit_amount  / 100.0)                    AS TotalDebit,
                SUM(jel.credit + jel.credit_amount / 100.0)                    AS TotalCredit,
                SUM((jel.debit  + jel.debit_amount  / 100.0) / i.fx_rate_used) AS OriginalDebit,
                SUM((jel.credit + jel.credit_amount / 100.0) / i.fx_rate_used) AS OriginalCredit
            FROM journal_entry_lines jel
            JOIN journal_entries je    ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = jel.chart_of_account_id
            JOIN invoices i            ON i.id   = je.reference_id AND je.reference_type = 'invoice'
            WHERE jel.tenant_id   = @TenantId
              AND jel.is_deleted  = false
              AND je.is_deleted   = false
              AND coa.is_deleted  = false
              AND i.is_deleted    = false
              AND i.currency     <> 'PHP'
              AND i.fx_rate_used  > 0
              AND je.entry_date  >= @From
              AND je.entry_date  <= @To
              AND lower(coa.account_type) IN ('revenue', 'cogs', 'expense')
            GROUP BY coa.account_code, coa.account_name, coa.account_type, i.currency
            ORDER BY coa.account_code
            """,
            new { TenantId = tenantId, From = from, To = to });
    }

    // ── Excel helpers ────────────────────────────────────────────────────────

    /// <summary>Columns: Account, Original Currency, Original Amount, FX Rate, PHP Equivalent, Note.</summary>
    private static void BuildFxDetailSheet(XLWorkbook wb, ConsolidatedPLResponse report)
    {
        var ws = wb.Worksheets.Add("FX Detail");
        var headers = new[] { "Account", "Original Currency", "Original Amount", "FX Rate", "PHP Equivalent", "Note" };
        for (int c = 0; c < headers.Length; c++)
        {
            ws.Cell(1, c + 1).Value = headers[c];
            ws.Cell(1, c + 1).Style.Font.Bold = true;
        }

        int row = 2;
        foreach (var d in report.ForeignDetails ?? [])
        {
            ws.Cell(row, 1).Value = $"{d.AccountCode} {d.AccountName}";
            ws.Cell(row, 2).Value = d.Currency;
            ws.Cell(row, 3).Value = d.OriginalAmountCentavos / 100.0;
            ws.Cell(row, 3).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 4).Value = (double)d.FxRateUsed;
            ws.Cell(row, 4).Style.NumberFormat.Format = "#,##0.0000";
            ws.Cell(row, 5).Value = d.PhpEquivalentCentavos / 100.0;
            ws.Cell(row, 5).Style.NumberFormat.Format = "₱#,##0.00";
            ws.Cell(row, 6).Value = "Weighted-average rate used on invoices";
            row++;
        }

        ws.Columns().AdjustToContents();
    }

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
