using ClosedXML.Excel;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Tax;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>
/// CRVA-97 — BIR tax SUMMARIES (decision support; not an official form, no e-filing). Owner + Accountant only.
/// Access and export are written to the audit log; the TIN is masked unless the caller is an Owner and never logged.
/// </summary>
[ApiController]
[Route("api/reports/bir")]
[Authorize(Policy = Policies.AccountantOrAbove)]
public class BirReportsController(
    DapperContext dapperContext,
    ITenantContext tenantContext,
    ISettingsRepository settingsRepository,
    IAuditService auditService) : ControllerBase
{
    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile()
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var p = await LoadProfileAsync(tenantId);
        return Ok(new { p.VatRegistered, p.VatRate, p.PercentageTaxRate });
    }

    [HttpPut("profile")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> UpdateProfile([FromBody] TaxProfileRequest request)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (request.VatRate is < 0 or > 0.5m || request.PercentageTaxRate is < 0 or > 0.5m)
            return UnprocessableEntity(new { error = "Rates must be between 0 and 0.5 (50%)." });

        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            UPDATE public.tenants
            SET vat_registered = @VatRegistered, vat_rate = @VatRate, percentage_tax_rate = @PercentageTaxRate, updated_at = NOW()
            WHERE id = @TenantId
            """,
            new { request.VatRegistered, request.VatRate, request.PercentageTaxRate, TenantId = tenantId });

        await auditService.LogAsync(new AuditEntry("tax_profile.updated", "TaxProfile", tenantId,
            AfterSnapshot: new { request.VatRegistered, request.VatRate, request.PercentageTaxRate }));
        return NoContent();
    }

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (from > to) return UnprocessableEntity(new { error = "'from' must not be after 'to'." });

        var data = await LoadAsync(tenantId, from, to);
        var report = BirTaxCalculator.Build(data.Profile, data.Invoices, data.Purchases, data.Ledger, from, to, data.Currency, DateTimeOffset.UtcNow);

        await auditService.LogAsync(new AuditEntry("bir.report.viewed", "BirReport", tenantId,
            AfterSnapshot: new { from, to }), cancellationToken);

        var tin = await MaskedTinAsync(tenantId);
        return Ok(new { report, tin, snapshotAt = report.GeneratedAt, invoicesConsidered = data.Invoices.Count });
    }

    [HttpGet("drilldown")]
    public async Task<IActionResult> GetDrilldown(
        [FromQuery] string section, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (from > to) return UnprocessableEntity(new { error = "'from' must not be after 'to'." });

        var data = await LoadAsync(tenantId, from, to);
        var rows = BirTaxCalculator.Drilldown(section, data.Profile, data.Invoices, data.Purchases, data.Ledger);
        return Ok(new { section, total = rows.Sum(r => r.AmountCentavos), rows });
    }

    [HttpPut("invoices/{id:guid}/vat-treatment")]
    public async Task<IActionResult> ClassifyInvoice(Guid id, [FromBody] ClassifyInvoiceRequest request)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (!VatTreatment.All.Contains(request.Treatment))
            return UnprocessableEntity(new { error = "Treatment must be vatable, zero_rated or exempt." });

        using var conn = dapperContext.CreateConnection();
        var n = await conn.ExecuteAsync(
            "UPDATE public.invoices SET vat_treatment = @T, updated_at = NOW() WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
            new { T = request.Treatment, Id = id, TenantId = tenantId });
        if (n == 0) return NotFound();

        await auditService.LogAsync(new AuditEntry("invoice.vat_treatment_set", "Invoice", id, AfterSnapshot: new { request.Treatment }));
        return NoContent();
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] DateOnly from, [FromQuery] DateOnly to)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (from > to) return UnprocessableEntity(new { error = "'from' must not be after 'to'." });

        var data = await LoadAsync(tenantId, from, to);
        var report = BirTaxCalculator.Build(data.Profile, data.Invoices, data.Purchases, data.Ledger, from, to, data.Currency, DateTimeOffset.UtcNow);
        var tenantName = tenantContext.Tenant?.Name ?? "";

        using var wb = new XLWorkbook();
        BirExport.BuildWorkbook(wb, report, tenantName);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        await auditService.LogAsync(new AuditEntry("bir.report.exported", "BirReport", tenantId, AfterSnapshot: new { from, to }));
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"bir-summary-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.xlsx");
    }

    // ── Data loading ─────────────────────────────────────────────────────────

    private record Loaded(
        BirTaxProfile Profile, string Currency, List<BirInvoice> Invoices, List<BirPurchase> Purchases, List<BirLedgerAccount> Ledger);

    private async Task<BirTaxProfile> LoadProfileAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleOrDefaultAsync<(bool Vat, decimal VatRate, decimal PtRate)?>(
            "SELECT vat_registered, vat_rate, percentage_tax_rate FROM public.tenants WHERE id = @Id", new { Id = tenantId });
        return row is { } r ? new BirTaxProfile(r.Vat, r.VatRate, r.PtRate) : new BirTaxProfile(false, 0.12m, 0.03m);
    }

    private async Task<string> MaskedTinAsync(Guid tenantId)
    {
        var profile = await settingsRepository.GetProfileAsync(tenantId);
        var tin = profile?.Tin;
        if (string.IsNullOrWhiteSpace(tin)) return "";
        var isOwner = Enum.TryParse<Role>(User.FindFirst(CoeurvaClaimTypes.TenantRole)?.Value, out var role) && role == Role.Owner;
        return isOwner ? tin : TinMask.Mask(tin);
    }

    private async Task<Loaded> LoadAsync(Guid tenantId, DateOnly from, DateOnly to)
    {
        var profile = await LoadProfileAsync(tenantId);
        var tz = tenantContext.Tenant?.Timezone;
        if (string.IsNullOrWhiteSpace(tz)) tz = "Asia/Manila";
        using var conn = dapperContext.CreateConnection();
        var subAccountId = tenantContext.ActiveSubAccountId;

        var invoices = (await conn.QueryAsync<InvoiceRow>(
            """
            SELECT i.id AS Id, i.invoice_number AS Number,
                   (i.issued_date AT TIME ZONE @Tz)::date AS IssuedDate,
                   NULLIF(TRIM(COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name)), '') AS Client,
                   i.currency AS Currency,
                   (COALESCE(i.subtotal, 0) - COALESCE(i.discount_amount, 0)) AS NetAmount,
                   COALESCE(i.tax_amount, 0) AS TaxAmount,
                   COALESCE(i.tax_rate, 0) AS TaxRate,
                   CASE WHEN i.currency = 'PHP' THEN 1 ELSE COALESCE(NULLIF(i.fx_rate_used, 0), 1) END AS FxRate,
                   i.vat_treatment AS StoredTreatment,
                   (c.id IS NOT NULL AND (c.tin IS NULL OR c.tin = '')) AS ClientMissingTin
            FROM invoices i
            LEFT JOIN contacts c ON c.id = i.client_id AND c.is_deleted = false
            WHERE i.tenant_id = @TenantId AND i.is_deleted = false
              AND i.status NOT IN ('draft', 'void', 'voided', 'cancelled')
              AND (i.issued_date AT TIME ZONE @Tz)::date BETWEEN @From AND @To
              AND (@SubAccountId::uuid IS NULL OR i.sub_account_id = @SubAccountId::uuid)
            ORDER BY i.issued_date, i.invoice_number
            """,
            new { TenantId = tenantId, Tz = tz, From = from.ToDateTime(TimeOnly.MinValue), To = to.ToDateTime(TimeOnly.MinValue), SubAccountId = subAccountId }))
            .Select(r => new BirInvoice(r.Id, r.Number, DateOnly.FromDateTime(r.IssuedDate), r.Client, r.Currency,
                r.NetAmount, r.TaxAmount, r.TaxRate, r.FxRate, r.StoredTreatment, r.ClientMissingTin))
            .ToList();

        var window = new
        {
            TenantId = tenantId,
            From = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ToExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            SubAccountId = subAccountId,
        };

        var purchases = profile.VatRegistered
            ? (await conn.QueryAsync<PurchaseRow>(
                """
                SELECT je.id AS EntryId, jel.id AS LineId, je.entry_date AS EntryDate,
                       COALESCE(je.entry_number, '') AS Reference,
                       (coa.account_code || ' ' || coa.account_name) AS Account,
                       GREATEST(ROUND(jel.debit * 100 + jel.debit_amount) - ROUND(jel.credit * 100 + jel.credit_amount), 0)::bigint AS Gross
                FROM journal_entry_lines jel
                JOIN journal_entries je    ON je.id  = jel.journal_entry_id
                JOIN chart_of_accounts coa ON coa.id = COALESCE(jel.chart_of_account_id, jel.account_id)
                WHERE jel.tenant_id = @TenantId AND je.tenant_id = @TenantId AND coa.tenant_id = @TenantId
                  AND je.is_posted = true AND je.is_deleted = false AND jel.is_deleted = false AND coa.is_deleted = false
                  AND coa.tax_treatment = 'vat_input' AND lower(coa.account_type) = 'expense'
                  AND je.entry_date >= @From AND je.entry_date < @ToExclusive
                  AND (@SubAccountId::uuid IS NULL OR COALESCE(jel.sub_account_id, je.sub_account_id) = @SubAccountId::uuid)
                ORDER BY je.entry_date
                """, window))
                .Where(p => p.Gross > 0)
                .Select(p => new BirPurchase(p.EntryId, p.LineId, DateOnly.FromDateTime(p.EntryDate), p.Reference, p.Account, p.Gross))
                .ToList()
            : [];

        var ledger = (await conn.QueryAsync<BirLedgerAccount>(
            """
            SELECT coa.id AS AccountId, coa.account_code AS Code, coa.account_name AS Name, lower(coa.account_type) AS Type,
                   CASE WHEN lower(coa.account_type) = 'revenue'
                        THEN ROUND(SUM(jel.credit * 100 + jel.credit_amount) - SUM(jel.debit * 100 + jel.debit_amount))::bigint
                        ELSE ROUND(SUM(jel.debit * 100 + jel.debit_amount) - SUM(jel.credit * 100 + jel.credit_amount))::bigint END AS AmountCentavos
            FROM journal_entry_lines jel
            JOIN journal_entries je    ON je.id  = jel.journal_entry_id
            JOIN chart_of_accounts coa ON coa.id = COALESCE(jel.chart_of_account_id, jel.account_id)
            WHERE jel.tenant_id = @TenantId AND je.tenant_id = @TenantId AND coa.tenant_id = @TenantId
              AND je.is_posted = true AND je.is_deleted = false AND jel.is_deleted = false AND coa.is_deleted = false
              AND lower(coa.account_type) IN ('revenue', 'expense', 'cogs')
              AND je.entry_date >= @From AND je.entry_date < @ToExclusive
              AND (@SubAccountId::uuid IS NULL OR COALESCE(jel.sub_account_id, je.sub_account_id) = @SubAccountId::uuid)
            GROUP BY coa.id, coa.account_code, coa.account_name, coa.account_type
            HAVING SUM(jel.debit * 100 + jel.debit_amount) <> 0 OR SUM(jel.credit * 100 + jel.credit_amount) <> 0
            ORDER BY coa.account_code
            """, window)).ToList();

        var currency = tenantContext.Tenant?.DefaultCurrency ?? "PHP";
        return new Loaded(profile, currency, invoices, purchases, ledger);
    }

    private record InvoiceRow(Guid Id, string Number, DateTime IssuedDate, string? Client, string Currency,
        decimal NetAmount, decimal TaxAmount, decimal TaxRate, decimal FxRate, string? StoredTreatment, bool ClientMissingTin);

    private record PurchaseRow(Guid EntryId, Guid LineId, DateTime EntryDate, string Reference, string Account, long Gross);
}

public record TaxProfileRequest(bool VatRegistered, decimal VatRate, decimal PercentageTaxRate);
public record ClassifyInvoiceRequest(string Treatment);

public static class TinMask
{
    /// <summary>Keeps only the last 3 characters (e.g. ***-***-123).</summary>
    public static string Mask(string tin)
    {
        var t = tin.Trim();
        return t.Length <= 3 ? new string('*', t.Length) : "***-***-" + t[^3..];
    }
}

public static class BirExport
{
    public static void BuildWorkbook(XLWorkbook wb, BirReport r, string tenantName)
    {
        static decimal P(long c) => c / 100m;
        void Header(IXLWorksheet ws, string title)
        {
            ws.Cell(1, 1).Value = tenantName;
            ws.Cell(2, 1).Value = $"{title} · {r.From:d MMM yyyy} – {r.To:d MMM yyyy}";
            ws.Cell(3, 1).Value = $"Snapshot {r.GeneratedAt:yyyy-MM-dd HH:mm} UTC";
        }
        void Footer(IXLWorksheet ws, int row)
        {
            ws.Cell(row + 1, 1).Value = r.Disclaimer;
            ws.Cell(row + 1, 1).Style.Font.Italic = true;
            ws.Columns().AdjustToContents();
        }

        if (r.Vat is { } v)
        {
            var ws = wb.AddWorksheet("VAT");
            Header(ws, "VAT summary");
            var rows = new (string, long)[]
            {
                ("VATable sales (net)", v.VatableSales), ("Zero-rated sales", v.ZeroRatedSales), ("Exempt sales", v.ExemptSales),
                ("Unclassified sales", v.UnclassifiedSales), ("Output VAT", v.OutputVat), ("Input VAT", v.InputVat),
                (v.IsCreditable ? "VAT creditable (excess input)" : "VAT payable", v.VatPayable),
            };
            var i = 5;
            foreach (var (label, amt) in rows) { ws.Cell(i, 1).Value = label; ws.Cell(i, 2).Value = P(amt); i++; }
            Footer(ws, i);
        }
        if (r.PercentageTax is { } p)
        {
            var ws = wb.AddWorksheet("Percentage tax");
            Header(ws, "Percentage tax summary");
            ws.Cell(5, 1).Value = "Gross receipts"; ws.Cell(5, 2).Value = P(p.GrossReceipts);
            ws.Cell(6, 1).Value = "Rate (configured)"; ws.Cell(6, 2).Value = p.Rate;
            ws.Cell(7, 1).Value = "Percentage tax"; ws.Cell(7, 2).Value = P(p.Tax);
            Footer(ws, 7);
        }
        var it = wb.AddWorksheet("Income tax base");
        Header(it, "Income-tax base (itemised, estimate)");
        it.Cell(5, 1).Value = "Gross income"; it.Cell(5, 2).Value = P(r.IncomeTaxBase.GrossIncome);
        it.Cell(6, 1).Value = "Allowable expenses"; it.Cell(6, 2).Value = P(r.IncomeTaxBase.AllowableExpenses);
        it.Cell(7, 1).Value = "Taxable income estimate"; it.Cell(7, 2).Value = P(r.IncomeTaxBase.TaxableIncomeEstimate);
        Footer(it, 7);

        var dq = wb.AddWorksheet("Data quality");
        Header(dq, "Data-quality warnings");
        var row = 5;
        foreach (var q in r.DataQuality) { dq.Cell(row, 1).Value = q.Severity; dq.Cell(row, 2).Value = q.Message; row++; }
        if (r.DataQuality.Count == 0) dq.Cell(5, 1).Value = "No issues found.";
        Footer(dq, row);
    }
}
