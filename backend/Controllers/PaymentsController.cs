using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("payments")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class PaymentsController(
    IPaymentRepository paymentRepository,
    IAuditService auditService,
    ITenantContext tenantContext,
    IAutoJournalService autoJournalService,
    IPaymentRecorder paymentRecorder,
    DapperContext dapperContext,
    IPaymentVoider paymentVoider) : ControllerBase
{
    private const string PhpExpr =
        "p.amount * CASE WHEN UPPER(COALESCE(p.currency, i.currency, 'PHP')) = 'PHP' THEN 1 " +
        "ELSE COALESCE(NULLIF(i.fx_rate_used, 0), NULLIF(p.fx_rate, 0), 1) END";

    private const string PaymentJoins =
        """
        FROM payments p
        LEFT JOIN invoices i ON i.id = p.invoice_id AND i.tenant_id = p.tenant_id
        LEFT JOIN contacts c ON c.id = i.client_id AND c.is_deleted = false
        LEFT JOIN users u ON u.id = p.recorded_by
        """;

    /// <summary>Server-side paged, sortable, filterable payment list with invoice number and client name (CRVA-94).</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] PaymentListQuery query,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var (where, args) = BuildFilter(query, tenantId);
        args.Add("PageSize", pageSize);
        args.Add("Offset", (page - 1) * pageSize);

        var sort = query.Sort?.ToLowerInvariant() switch
        {
            "amount" => "p.amount",
            "invoice" => "i.invoice_number",
            "client" => "ClientName",
            _ => "p.paid_at",
        };
        var dir = string.Equals(query.Dir, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";

        using var conn = dapperContext.CreateConnection();
        var total = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition($"SELECT COUNT(*) {PaymentJoins} WHERE {where}", args, cancellationToken: cancellationToken));

        var rows = (await conn.QueryAsync<PaymentListRow>(
            new CommandDefinition(
                $"""
                SELECT p.id AS Id, p.paid_at AS PaidAt, p.amount AS Amount,
                       COALESCE(p.currency, i.currency, 'PHP') AS Currency,
                       p.fx_rate AS FxRate, p.foreign_amount AS ForeignAmount,
                       ({PhpExpr}) AS PhpAmount,
                       p.method AS Method, p.provider AS Provider, p.payment_type AS PaymentType,
                       p.reference_number AS ReferenceNumber,
                       p.invoice_id AS InvoiceId, i.invoice_number AS InvoiceNumber,
                       TRIM(COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name)) AS ClientName,
                       COALESCE(NULLIF(u.full_name, ''), u.email) AS RecordedByName
                {PaymentJoins}
                WHERE {where}
                ORDER BY {sort} {dir} NULLS LAST, p.created_at DESC
                LIMIT @PageSize OFFSET @Offset
                """,
                args, cancellationToken: cancellationToken))).ToList();

        foreach (var r in rows) r.MethodLabel = PaymentMethodLabels.Normalize(r.Method, r.Provider);

        return Ok(new { items = rows, total, page, pageSize });
    }

    /// <summary>Totals, previous-period delta, method mix, FX receipts (PHP equivalents) and open receivables for the period.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] DateTimeOffset? compareFrom = null,
        [FromQuery] DateTimeOffset? compareTo = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();
        if (to < from)
            return BadRequest(new { error = "'to' must not be before 'from'." });

        var (prevFrom, prevTo) = compareFrom is { } cf && compareTo is { } ct
            ? (cf, ct)
            : ProfitAndLossCalculator.PreviousPeriod(from, to);

        using var conn = dapperContext.CreateConnection();

        var groups = (await conn.QueryAsync<PaymentSummaryInput>(
            new CommandDefinition(
                $"""
                SELECT p.method AS Method,
                       COALESCE(p.currency, i.currency, 'PHP') AS Currency,
                       SUM(p.amount) AS Amount,
                       SUM({PhpExpr}) AS PhpAmount,
                       COUNT(*)::int AS Count,
                       MAX(i.issued_date) AS RateDate
                {PaymentJoins}
                WHERE p.tenant_id = @TenantId AND p.is_deleted = false
                  AND p.paid_at >= @From AND p.paid_at <= @To {SubAccountClause()}
                GROUP BY p.method, COALESCE(p.currency, i.currency, 'PHP')
                """,
                new { TenantId = tenantId, From = from, To = to, SubAccountId = tenantContext.ActiveSubAccountId },
                cancellationToken: cancellationToken))).ToList();

        var previousTotal = await conn.ExecuteScalarAsync<decimal?>(
            new CommandDefinition(
                $"""
                SELECT SUM({PhpExpr})
                {PaymentJoins}
                WHERE p.tenant_id = @TenantId AND p.is_deleted = false
                  AND p.paid_at >= @From AND p.paid_at <= @To {SubAccountClause()}
                """,
                new { TenantId = tenantId, From = prevFrom, To = prevTo, SubAccountId = tenantContext.ActiveSubAccountId },
                cancellationToken: cancellationToken)) ?? 0m;

        var awaiting = await conn.ExecuteScalarAsync<decimal?>(
            new CommandDefinition(
                """
                SELECT SUM(i.outstanding_balance * CASE WHEN UPPER(i.currency) = 'PHP' THEN 1 ELSE COALESCE(NULLIF(i.fx_rate_used, 0), 1) END)
                FROM invoices i
                WHERE i.tenant_id = @TenantId AND i.is_deleted = false AND i.status IN ('sent', 'viewed', 'overdue')
                """,
                new { TenantId = tenantId }, cancellationToken: cancellationToken)) ?? 0m;

        var summary = PaymentSummaryBuilder.Build(groups, previousTotal);
        return Ok(new
        {
            summary.Total, summary.PreviousTotal, summary.DeltaPct, summary.Count,
            summary.ByMethod, summary.ByCurrency, summary.FxReceivedPhp,
            awaitingPayment = awaiting,
        });
    }

    /// <summary>CSV export of the transactions matching the current filters (capped at 50,000 rows).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] PaymentListQuery query,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var (where, args) = BuildFilter(query, tenantId);
        using var conn = dapperContext.CreateConnection();
        var rows = (await conn.QueryAsync<PaymentListRow>(
            new CommandDefinition(
                $"""
                SELECT p.paid_at AS PaidAt, p.amount AS Amount, COALESCE(p.currency, i.currency, 'PHP') AS Currency,
                       ({PhpExpr}) AS PhpAmount, p.method AS Method, p.provider AS Provider, p.payment_type AS PaymentType,
                       p.reference_number AS ReferenceNumber, i.invoice_number AS InvoiceNumber,
                       TRIM(COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name)) AS ClientName,
                       COALESCE(NULLIF(u.full_name, ''), u.email) AS RecordedByName
                {PaymentJoins}
                WHERE {where}
                ORDER BY p.paid_at DESC LIMIT 50000
                """,
                args, cancellationToken: cancellationToken))).ToList();

        var csv = PaymentCsv.Build(rows);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8",
            $"payments-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    private string SubAccountClause() =>
        tenantContext.ActiveSubAccountId.HasValue ? "AND (p.sub_account_id = @SubAccountId OR p.sub_account_id IS NULL)" : "";

    private (string Where, DynamicParameters Args) BuildFilter(PaymentListQuery q, Guid tenantId)
    {
        var args = new DynamicParameters();
        args.Add("TenantId", tenantId);
        var where = new List<string> { "p.tenant_id = @TenantId", "p.is_deleted = false" };

        if (tenantContext.ActiveSubAccountId is { } sub)
        {
            where.Add("(p.sub_account_id = @SubAccountId OR p.sub_account_id IS NULL)");
            args.Add("SubAccountId", sub);
        }
        if (q.From is { } from) { where.Add("p.paid_at >= @From"); args.Add("From", from); }
        if (q.To is { } to) { where.Add("p.paid_at <= @To"); args.Add("To", to); }
        if (q.InvoiceId is { } inv) { where.Add("p.invoice_id = @InvoiceId"); args.Add("InvoiceId", inv); }
        if (q.ClientId is { } cl) { where.Add("i.client_id = @ClientId"); args.Add("ClientId", cl); }
        if (!string.IsNullOrWhiteSpace(q.Type)) { where.Add("p.payment_type = @Type"); args.Add("Type", q.Type.Trim().ToLowerInvariant()); }

        if (!string.IsNullOrWhiteSpace(q.Method))
        {
            if (PaymentMethodLabels.RawValuesByLabel.TryGetValue(q.Method.Trim(), out var raw))
            {
                where.Add("LOWER(COALESCE(p.method, '')) = ANY(@MethodRaw)");
                args.Add("MethodRaw", raw);
            }
            else
            {
                // "Other" = anything that is not one of the named methods
                where.Add("NOT (LOWER(COALESCE(p.method, '')) = ANY(@KnownRaw))");
                args.Add("KnownRaw", PaymentMethodLabels.RawValuesByLabel.Values.SelectMany(v => v).ToArray());
            }
        }

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            where.Add("(i.invoice_number ILIKE @Search OR COALESCE(c.first_name || ' ' || c.last_name, c.first_name, c.last_name, '') ILIKE @Search)");
            args.Add("Search", $"%{term}%");
        }

        return (string.Join(" AND ", where), args);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public async Task<IActionResult> Record(
        [FromBody] RecordPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var payment = new Payment
        {
            TenantId        = tenantId,
            ReferenceNumber = request.ReferenceNumber,
            Amount          = request.Amount,
            PaidAt          = request.PaidAt,
            InvoiceId       = request.InvoiceId,
            FxRate          = request.FxRate ?? 1m,
            ForeignAmount   = request.ForeignAmount ?? 0m
        };

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        payment.SubAccountId = tenantContext.ActiveSubAccountId;

        await conn.ExecuteAsync(
            """
            INSERT INTO payments
                (id, tenant_id, sub_account_id, reference_number, amount, paid_at,
                 invoice_id, fx_rate, foreign_amount, is_deleted, created_at, updated_at)
            VALUES
                (@Id, @TenantId, @SubAccountId, @ReferenceNumber, @Amount, @PaidAt,
                 @InvoiceId, @FxRate, @ForeignAmount, false, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                payment.Id,
                payment.TenantId,
                payment.SubAccountId,
                payment.ReferenceNumber,
                payment.Amount,
                payment.PaidAt,
                payment.InvoiceId,
                payment.FxRate,
                payment.ForeignAmount,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            },
            tx);

        await autoJournalService.GeneratePaymentJournalAsync(payment.Id, userId, tx);

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.recorded",
            EntityType:    "Payment",
            EntityId:      payment.Id,
            AfterSnapshot: new { payment.ReferenceNumber, payment.Amount, payment.PaidAt }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, payment);
    }

    /// <summary>Record an offline payment (cash / cheque / bank transfer) against an invoice (CRVA-80).</summary>
    [HttpPost("/invoices/{invoiceId:guid}/payments")]
    [Authorize(Policy = Policies.StaffOrAbove)] // OQ-107-3: Staff may record offline payments (matches the role description and the UI)
    [Idempotent]
    public async Task<IActionResult> RecordOffline(
        Guid invoiceId,
        [FromBody] RecordOfflinePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var method = request.Method?.Trim().ToLowerInvariant();
        if (method is not ("cash" or "cheque" or "bank_transfer"))
            return BadRequest(new { error = "Method must be one of: cash, cheque, bank_transfer." });

        if (method == "cheque" && string.IsNullOrWhiteSpace(request.ReferenceNumber))
            return BadRequest(new { error = "A reference number is required for cheque payments." });

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        // Tenant guard: the invoice must belong to the caller's tenant.
        var owned = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM invoices WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false)",
            new { Id = invoiceId, TenantId = tenantId }, tx);
        if (!owned) return NotFound();

        var result = await paymentRecorder.RecordAsync(
            tx,
            new RecordPaymentCommand(
                invoiceId, request.Amount, "offline", method, request.PaymentDate,
                request.ReferenceNumber, request.Notes, userId),
            cancellationToken);

        if (result.Outcome != RecordPaymentOutcome.Recorded)
        {
            await tx.RollbackAsync(cancellationToken);
            return result.Outcome == RecordPaymentOutcome.InvoiceNotFound
                ? NotFound()
                : BadRequest(new { error = result.Error });
        }

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.recorded",
            EntityType:    "Payment",
            EntityId:      result.PaymentId!.Value,
            AfterSnapshot: new { invoiceId, request.Amount, Method = method, request.ReferenceNumber, request.PaymentDate, PaymentType = "offline" }
        ), cancellationToken);

        return Ok(new
        {
            paymentId          = result.PaymentId,
            invoiceId,
            status             = result.InvoiceStatus,
            amountPaid         = result.AmountPaid,
            outstandingBalance = result.OutstandingBalance,
        });
    }

    /// <summary>Payment history for an invoice: online + offline, with a running balance.</summary>
    [HttpGet("/invoices/{invoiceId:guid}/payments")]
    public async Task<IActionResult> ListForInvoice(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        using var conn = dapperContext.CreateConnection();
        var rows = (await conn.QueryAsync<PaymentHistoryRow>(
            new CommandDefinition(
                """
                SELECT p.id, p.paid_at AS PaidAt, p.payment_type AS PaymentType, p.method AS Method,
                       p.amount AS Amount, p.reference_number AS ReferenceNumber, p.recorded_by AS RecordedBy,
                       COALESCE(NULLIF(u.full_name, ''), u.email) AS RecordedByName
                FROM payments p
                JOIN invoices i ON i.id = p.invoice_id
                LEFT JOIN users u ON u.id = p.recorded_by
                WHERE p.invoice_id = @InvoiceId AND i.tenant_id = @TenantId AND p.is_deleted = false
                ORDER BY p.paid_at ASC, p.created_at ASC
                """,
                new { InvoiceId = invoiceId, TenantId = tenantId },
                cancellationToken: cancellationToken))).ToList();

        var total = await conn.ExecuteScalarAsync<decimal?>(
            new CommandDefinition(
                "SELECT amount FROM invoices WHERE id = @Id AND tenant_id = @TenantId",
                new { Id = invoiceId, TenantId = tenantId }, cancellationToken: cancellationToken));
        if (total is null) return NotFound();

        var running = total.Value;
        return Ok(rows.Select(r =>
        {
            running -= r.Amount;
            return new
            {
                r.Id, r.PaidAt, r.PaymentType, r.Method, r.Amount, r.ReferenceNumber,
                r.RecordedBy, r.RecordedByName, runningBalance = running,
            };
        }));
    }

    /// <summary>Voids a payment: restores the invoice balance, posts a reversing journal entry and writes an audit entry.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> SoftDelete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken) as NpgsqlTransaction
            ?? throw new InvalidOperationException("Failed to begin transaction.");

        var result = await paymentVoider.VoidAsync(tx, tenantId, id, userId, cancellationToken);
        if (result.Outcome == VoidPaymentOutcome.NotFound)
        {
            await tx.RollbackAsync(cancellationToken);
            return NotFound();
        }

        await tx.CommitAsync(cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.voided",
            EntityType:    "Payment",
            EntityId:      id,
            AfterSnapshot: new { result.InvoiceId, result.Amount, result.InvoiceStatus }
        ), cancellationToken);

        return NoContent();
    }
}

public sealed class PaymentListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public string? Method { get; set; }
    public string? Type { get; set; }
    public Guid? InvoiceId { get; set; }
    public Guid? ClientId { get; set; }
    public string? Search { get; set; }
}

public sealed class PaymentListRow
{
    public Guid Id { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "PHP";
    public decimal FxRate { get; set; }
    public decimal ForeignAmount { get; set; }
    public decimal PhpAmount { get; set; }
    public string? Method { get; set; }
    public string MethodLabel { get; set; } = PaymentMethodLabels.Other;
    public string? Provider { get; set; }
    public string PaymentType { get; set; } = "offline";
    public string? ReferenceNumber { get; set; }
    public Guid? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? ClientName { get; set; }
    public string? RecordedByName { get; set; }
}

public static class PaymentCsv
{
    public static string Build(IEnumerable<PaymentListRow> rows)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Date,Invoice,Client,Method,Type,Reference,Amount,Currency,PHP equivalent,Recorded by");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(',', new[]
            {
                Cell(r.PaidAt.ToString("yyyy-MM-dd")), Cell(r.InvoiceNumber), Cell(r.ClientName),
                Cell(PaymentMethodLabels.Normalize(r.Method, r.Provider)), Cell(r.PaymentType), Cell(r.ReferenceNumber),
                r.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), Cell(r.Currency),
                r.PhpAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), Cell(r.RecordedByName),
            }));
        }
        return sb.ToString();
    }

    /// <summary>RFC 4180 quoting plus a leading-quote guard so spreadsheet formulas (=,+,-,@) from user text are not executed.</summary>
    public static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

public record RecordPaymentRequest(
    string ReferenceNumber,
    decimal Amount,
    DateTimeOffset PaidAt,
    Guid? InvoiceId = null,
    decimal? FxRate = null,
    decimal? ForeignAmount = null);

public record RecordOfflinePaymentRequest(
    decimal Amount,
    string? Method,
    DateTimeOffset PaymentDate,
    string? ReferenceNumber = null,
    string? Notes = null);

public sealed class PaymentHistoryRow
{
    public Guid Id { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public string PaymentType { get; set; } = "offline";
    public string? Method { get; set; }
    public decimal Amount { get; set; }
    public string? ReferenceNumber { get; set; }
    public Guid? RecordedBy { get; set; }
    public string? RecordedByName { get; set; }
}
