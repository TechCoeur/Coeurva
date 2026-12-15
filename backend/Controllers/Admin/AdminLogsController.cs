using System.Security.Claims;
using System.Text;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record TriageRequest(string State, string? Note);

/// <summary>
/// CRVA-101 Error Log + Activity Log (Support Portal). There is deliberately no PUT/PATCH/DELETE here: entries are append-only (AC-L-5).
/// Defaults for the open questions: support_agent sees redacted messages but never stack traces or CSV exports (OQ-L-3, AC-L-4);
/// retention 90 days (errors) / 365 days (activity) (OQ-L-1).
/// </summary>
[ApiController]
[Route("api/admin/logs")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminLogsController(DapperContext dapperContext) : ControllerBase
{
    private Guid? CurrentUserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;

    private async Task<string?> RoleAsync()
    {
        if (CurrentUserId is not { } id) return null;
        using var conn = dapperContext.CreateConnection();
        return await conn.ExecuteScalarAsync<string?>("SELECT portal_role FROM public.admin_users WHERE id = @Id", new { Id = id });
    }

    public sealed class ErrorRow
    {
        public Guid Id { get; set; }
        public DateTime OccurredAt { get; set; }
        public string Severity { get; set; } = "error";
        public string ErrorType { get; set; } = "";
        public string Route { get; set; } = "";
        public string Message { get; set; } = "";
        public int? HttpStatus { get; set; }
        public Guid? TenantId { get; set; }
        public string? TenantName { get; set; }
        public string? CorrelationId { get; set; }
        public string? Fingerprint { get; set; }
        public string TriageState { get; set; } = "open";
        public string? TriageNote { get; set; }
        public int Count { get; set; } = 1;
        public DateTime? FirstSeen { get; set; }
        public DateTime? LastSeen { get; set; }
    }

    private static readonly Dictionary<string, string> ErrorSort = new()
    {
        ["time"] = "e.occurred_at", ["severity"] = "e.severity", ["route"] = "e.source", ["status"] = "e.http_status", ["type"] = "e.error_type",
    };

    private const string ErrorWhere = """
        WHERE (@From IS NULL OR e.occurred_at >= @From) AND (@To IS NULL OR e.occurred_at < @To)
          AND (@Severity IS NULL OR e.severity = @Severity)
          AND (@TenantId IS NULL OR e.tenant_id = @TenantId)
          AND (@Route IS NULL OR e.source ILIKE @Route)
          AND (@Status IS NULL OR e.http_status = @Status)
          AND (@State IS NULL OR e.triage_state = @State)
          AND (@Q IS NULL OR e.message ILIKE @Q OR e.error_type ILIKE @Q OR e.correlation_id = @QExact)
        """;

    [HttpGet("errors")]
    public async Task<IActionResult> Errors(
        [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? severity = null, [FromQuery] Guid? tenantId = null,
        [FromQuery] string? route = null, [FromQuery] int? status = null, [FromQuery] string? state = null, [FromQuery] string? q = null,
        [FromQuery] bool grouped = true, [FromQuery] string sort = "time", [FromQuery] string dir = "desc",
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var orderBy = ErrorSort.GetValueOrDefault(sort, "e.occurred_at");
        var direction = string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
        var args = new
        {
            From = from, To = to, Severity = Nullable(severity), TenantId = tenantId, Route = string.IsNullOrWhiteSpace(route) ? null : $"%{route.Trim()}%", Status = status,
            State = Nullable(state), Q = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%", QExact = q?.Trim(), Take = pageSize, Skip = (page - 1) * pageSize,
        };

        using var conn = dapperContext.CreateConnection();
        if (grouped)
        {
            // One row per fingerprint: count, first/last seen and the latest occurrence as the sample (AC-L-2).
            var total = await conn.ExecuteScalarAsync<int>($"SELECT COUNT(DISTINCT COALESCE(e.fingerprint, e.id::text)) FROM public.app_errors e {ErrorWhere}", args);
            var groupOrder = sort switch { "count" => "Count", "first" => "FirstSeen", _ => "LastSeen" };
            var rows = await conn.QueryAsync<ErrorRow>(
                $"""
                SELECT DISTINCT ON (g.fp) e.id AS Id, e.occurred_at AS OccurredAt, e.severity AS Severity, e.error_type AS ErrorType, e.source AS Route, e.message AS Message,
                       e.http_status AS HttpStatus, e.tenant_id AS TenantId, e.correlation_id AS CorrelationId, e.fingerprint AS Fingerprint,
                       e.triage_state AS TriageState, e.triage_note AS TriageNote, g.cnt AS Count, g.first_seen AS FirstSeen, g.last_seen AS LastSeen
                FROM (
                    SELECT COALESCE(e.fingerprint, e.id::text) AS fp, COUNT(*)::int AS cnt, MIN(e.occurred_at) AS first_seen, MAX(e.occurred_at) AS last_seen
                    FROM public.app_errors e {ErrorWhere} GROUP BY 1
                ) g
                JOIN public.app_errors e ON COALESCE(e.fingerprint, e.id::text) = g.fp AND e.occurred_at = g.last_seen
                ORDER BY g.fp, e.occurred_at DESC
                """, args);
            var ordered = (groupOrder switch { "Count" => rows.OrderBy(r => r.Count), "FirstSeen" => rows.OrderBy(r => r.FirstSeen), _ => rows.OrderBy(r => r.LastSeen) });
            var page1 = (direction == "ASC" ? ordered : ordered.Reverse()).Skip(args.Skip).Take(pageSize).ToList();
            return Ok(new { items = page1, total, page, pageSize, grouped = true });
        }

        var count = await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM public.app_errors e {ErrorWhere}", args);
        var flat = await conn.QueryAsync<ErrorRow>(
            $"""
            SELECT e.id AS Id, e.occurred_at AS OccurredAt, e.severity AS Severity, e.error_type AS ErrorType, e.source AS Route, e.message AS Message, e.http_status AS HttpStatus,
                   e.tenant_id AS TenantId, e.correlation_id AS CorrelationId, e.fingerprint AS Fingerprint, e.triage_state AS TriageState, e.triage_note AS TriageNote
            FROM public.app_errors e {ErrorWhere}
            ORDER BY {orderBy} {direction}, e.id LIMIT @Take OFFSET @Skip
            """, args);
        return Ok(new { items = flat, total = count, page, pageSize, grouped = false });
    }

    [HttpGet("errors/{id:guid}")]
    public async Task<IActionResult> ErrorDetail(Guid id)
    {
        using var conn = dapperContext.CreateConnection();
        var e = await conn.QuerySingleOrDefaultAsync<ErrorRow>(
            """
            SELECT e.id AS Id, e.occurred_at AS OccurredAt, e.severity AS Severity, e.error_type AS ErrorType, e.source AS Route, e.message AS Message, e.http_status AS HttpStatus,
                   e.tenant_id AS TenantId, t.name AS TenantName, e.correlation_id AS CorrelationId, e.fingerprint AS Fingerprint, e.triage_state AS TriageState, e.triage_note AS TriageNote
            FROM public.app_errors e LEFT JOIN public.tenants t ON t.id = e.tenant_id WHERE e.id = @Id
            """, new { Id = id });
        if (e is null) return NotFound();

        // Stack traces: portal admins only (AC-L-4). Support agents get the redacted message, never the trace.
        string? stack = null;
        if (await RoleAsync() == "admin")
            stack = await conn.ExecuteScalarAsync<string?>("SELECT stack_trace FROM public.app_errors WHERE id = @Id", new { Id = id });
        return Ok(new { error = e, stackTrace = stack, canSeeStack = stack is not null || await RoleAsync() == "admin" });
    }

    /// <summary>Acknowledge / resolve every occurrence that shares the fingerprint of the given error. The AdminActivity trail records who did it.</summary>
    [HttpPost("errors/{id:guid}/triage")]
    [AdminActivity]
    public async Task<IActionResult> Triage(Guid id, [FromBody] TriageRequest request)
    {
        if (request.State is not ("open" or "acknowledged" or "resolved")) return UnprocessableEntity(new { error = "State must be open, acknowledged or resolved." });
        if (CurrentUserId is not { } userId) return Unauthorized();
        var note = LogRedactor.Redact(request.Note, 500);

        using var conn = dapperContext.CreateConnection();
        var n = await conn.ExecuteAsync(
            """
            UPDATE public.app_errors SET triage_state = @State, triage_note = @Note, triaged_by = @UserId, triaged_at = now()
            WHERE id = @Id OR (fingerprint IS NOT NULL AND fingerprint = (SELECT fingerprint FROM public.app_errors WHERE id = @Id))
            """, new { Id = id, request.State, Note = note, UserId = userId });
        return n == 0 ? NotFound() : NoContent();
    }

    // ── Activity log ─────────────────────────────────────────────────────────

    public sealed class ActivityRow
    {
        public Guid Id { get; set; }
        public DateTime OccurredAt { get; set; }
        public string? ActorEmail { get; set; }
        public string? ActorRole { get; set; }
        public string Action { get; set; } = "";
        public string? TargetType { get; set; }
        public string? TargetId { get; set; }
        public Guid? TenantId { get; set; }
        public string? IpAddress { get; set; }
        public int? HttpStatus { get; set; }
    }

    private const string ActivityWhere = """
        WHERE (@Actor IS NULL OR a.actor_email ILIKE @Actor OR a.actor_id::text = @ActorExact)
          AND (@Action IS NULL OR a.action ILIKE @Action)
          AND (@TenantId IS NULL OR a.tenant_id = @TenantId)
          AND (@From IS NULL OR a.occurred_at >= @From) AND (@To IS NULL OR a.occurred_at < @To)
        """;

    private static object ActivityArgs(string? actor, string? action, Guid? tenantId, DateTime? from, DateTime? to) => new
    {
        Actor = string.IsNullOrWhiteSpace(actor) ? null : $"%{actor.Trim()}%", ActorExact = actor?.Trim(),
        Action = string.IsNullOrWhiteSpace(action) ? null : $"%{action.Trim()}%", TenantId = tenantId, From = from, To = to,
    };

    private const string ActivitySelect = """
        SELECT a.id AS Id, a.occurred_at AS OccurredAt, a.actor_email AS ActorEmail, a.actor_role AS ActorRole, a.action AS Action,
               a.target_type AS TargetType, a.target_id AS TargetId, a.tenant_id AS TenantId, a.ip_address AS IpAddress, a.http_status AS HttpStatus
        FROM public.admin_activity_logs a
        """;

    [HttpGet("activity")]
    public async Task<IActionResult> Activity([FromQuery] string? actor = null, [FromQuery] string? action = null, [FromQuery] Guid? tenantId = null,
        [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var filter = ActivityArgs(actor, action, tenantId, from, to);
        using var conn = dapperContext.CreateConnection();
        var total = await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM public.admin_activity_logs a {ActivityWhere}", filter);
        var rows = await conn.QueryAsync<ActivityRow>($"{ActivitySelect} {ActivityWhere} ORDER BY a.occurred_at DESC, a.id LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", filter);
        return Ok(new { items = rows, total, page, pageSize, canExport = await RoleAsync() == "admin" });
    }

    [HttpGet("activity/export")]
    public async Task<IActionResult> ExportActivity([FromQuery] string? actor = null, [FromQuery] string? action = null, [FromQuery] Guid? tenantId = null,
        [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        if (await RoleAsync() != "admin") return Forbid(); // support_agent cannot export (AC-L-4)
        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<ActivityRow>($"{ActivitySelect} {ActivityWhere} ORDER BY a.occurred_at DESC LIMIT 50000", ActivityArgs(actor, action, tenantId, from, to));

        var sb = new StringBuilder("time,actor,role,action,target_type,target_id,tenant_id,ip,status\n");
        foreach (var r in rows)
            sb.AppendLine(string.Join(',', new[] { r.OccurredAt.ToString("u"), r.ActorEmail, r.ActorRole, r.Action, r.TargetType, r.TargetId, r.TenantId?.ToString(), r.IpAddress, r.HttpStatus?.ToString() }.Select(Csv)));
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"admin-activity-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>CSV-injection safe: values starting with = + - @ are prefixed so spreadsheets never evaluate them.</summary>
    public static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.Contains(',') || v.Contains('"') || v.Contains('\n') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    private static string? Nullable(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
