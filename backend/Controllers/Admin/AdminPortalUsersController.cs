using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record PortalUserResult(
    Guid Id,
    string FullName,
    string Email,
    string PortalRole,
    bool IsActive,
    DateTime? LastLoginAt,
    DateTime CreatedAt,
    string? CreatedByName,
    string? SuspensionReason,
    DateTime? SuspendedAt);

public record InvitePortalUserRequest(string FullName, string Email, string PortalRole);
public record SuspendPortalUserRequest(string Reason);

public record AgentActivityEntry(
    DateTime PerformedAt,
    string Action,
    string EntityType,
    Guid EntityId,
    Guid? TenantId,
    string? TenantName,
    string? OldValue,
    string? NewValue);

public record AgentActivitySummary(
    int TotalActions,
    int PlanOverrides,
    int Suspensions,
    DateTime? LastActiveAt);

[ApiController]
[Route("api/admin/portal-users")]
[Authorize(Policy = Policies.AdminOnly)]
[AdminActivity]
public class AdminPortalUsersController(
    DapperContext dapperContext,
    IConfiguration configuration,
    HttpClient httpClient,
    IAuditService auditService,
    ILogger<AdminPortalUsersController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")!.Value);

    // GET /api/admin/portal-users
    [HttpGet]
    public async Task<IActionResult> List()
    {
        using var conn = dapperContext.CreateConnection();

        var results = await conn.QueryAsync<PortalUserResult>(
            """
            SELECT
                u.id                AS Id,
                u.full_name         AS FullName,
                u.email             AS Email,
                u.portal_role       AS PortalRole,
                u.is_active         AS IsActive,
                u.last_login_at     AS LastLoginAt,
                u.created_at        AS CreatedAt,
                creator.full_name   AS CreatedByName,
                u.suspension_reason AS SuspensionReason,
                u.suspended_at      AS SuspendedAt
            FROM public.admin_users u
            LEFT JOIN public.admin_users creator ON creator.id = u.created_by
            ORDER BY u.created_at ASC
            """);

        return Ok(results);
    }

    // GET /api/admin/portal-users/{id}
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        using var conn = dapperContext.CreateConnection();

        var result = await conn.QuerySingleOrDefaultAsync<PortalUserResult>(
            """
            SELECT
                u.id                AS Id,
                u.full_name         AS FullName,
                u.email             AS Email,
                u.portal_role       AS PortalRole,
                u.is_active         AS IsActive,
                u.last_login_at     AS LastLoginAt,
                u.created_at        AS CreatedAt,
                creator.full_name   AS CreatedByName,
                u.suspension_reason AS SuspensionReason,
                u.suspended_at      AS SuspendedAt
            FROM public.admin_users u
            LEFT JOIN public.admin_users creator ON creator.id = u.created_by
            WHERE u.id = @Id
            """,
            new { Id = id });

        if (result is null)
            return NotFound();

        return Ok(result);
    }

    // GET /api/admin/portal-users/{id}/activity
    [HttpGet("{id:guid}/activity")]
    public async Task<IActionResult> GetActivity(
        Guid id,
        [FromQuery] string? action = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        if (pageSize > 200) pageSize = 200;
        var offset = (page - 1) * pageSize;

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.admin_users WHERE id = @Id)",
            new { Id = id });

        if (!exists)
            return NotFound(new { error = "Portal user not found." });

        var filterParams = new
        {
            UserId = id,
            Action = action,
            FromDate = fromDate,
            ToDate = toDate,
            PageSize = pageSize,
            Offset = offset,
        };

        const string whereClause = """
            WHERE al.user_id = @UserId
              AND (@Action::varchar     IS NULL OR al.action      = @Action)
              AND (@FromDate::timestamptz IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate::timestamptz   IS NULL OR al.created_at <= @ToDate)
            """;

        var totalCount = await conn.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM public.audit_logs al {whereClause}",
            filterParams);

        var entries = await conn.QueryAsync<AgentActivityEntry>(
            $"""
            SELECT
                al.created_at       AS PerformedAt,
                al.action           AS Action,
                al.entity_type      AS EntityType,
                al.entity_id        AS EntityId,
                al.tenant_id        AS TenantId,
                t.business_name     AS TenantName,
                al.before_snapshot  AS OldValue,
                al.after_snapshot   AS NewValue
            FROM public.audit_logs al
            LEFT JOIN public.tenants t ON t.id = al.tenant_id
            {whereClause}
            ORDER BY al.created_at DESC
            LIMIT @PageSize OFFSET @Offset
            """,
            filterParams);

        var summary = await conn.QuerySingleAsync<AgentActivitySummary>(
            """
            SELECT
                COUNT(*)                                                          AS TotalActions,
                COUNT(*) FILTER (WHERE action = 'PLAN_OVERRIDE')                   AS PlanOverrides,
                COUNT(*) FILTER (WHERE action IN ('PORTAL_USER_SUSPENDED', 'TENANT_SUSPENDED')) AS Suspensions,
                MAX(created_at)                                                    AS LastActiveAt
            FROM public.audit_logs
            WHERE user_id = @UserId
            """,
            new { UserId = id });

        return Ok(new { totalCount, page, pageSize, entries, summary });
    }

    // GET /api/admin/portal-users/{id}/activity/export
    [HttpGet("{id:guid}/activity/export")]
    public async Task<IActionResult> ExportActivity(
        Guid id,
        [FromQuery] string? action = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.admin_users WHERE id = @Id)",
            new { Id = id });

        if (!exists)
            return NotFound(new { error = "Portal user not found." });

        const string whereClause = """
            WHERE al.user_id = @UserId
              AND (@Action::varchar     IS NULL OR al.action      = @Action)
              AND (@FromDate::timestamptz IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate::timestamptz   IS NULL OR al.created_at <= @ToDate)
            """;

        var entries = await conn.QueryAsync<AgentActivityEntry>(
            $"""
            SELECT
                al.created_at       AS PerformedAt,
                al.action           AS Action,
                al.entity_type      AS EntityType,
                al.entity_id        AS EntityId,
                al.tenant_id        AS TenantId,
                t.business_name     AS TenantName,
                al.before_snapshot  AS OldValue,
                al.after_snapshot   AS NewValue
            FROM public.audit_logs al
            LEFT JOIN public.tenants t ON t.id = al.tenant_id
            {whereClause}
            ORDER BY al.created_at DESC
            """,
            new { UserId = id, Action = action, FromDate = fromDate, ToDate = toDate });

        var sb = new StringBuilder();
        sb.AppendLine("Timestamp (UTC),Action,Entity Type,Entity ID,Tenant,Old Value,New Value");

        foreach (var e in entries)
        {
            sb.AppendLine(string.Join(',', [
                CsvEscape(e.PerformedAt.ToString("yyyy-MM-dd HH:mm:ss")),
                CsvEscape(e.Action),
                CsvEscape(e.EntityType),
                CsvEscape(e.EntityId.ToString()),
                CsvEscape(e.TenantName ?? ""),
                CsvEscape(e.OldValue ?? ""),
                CsvEscape(e.NewValue ?? ""),
            ]));
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var filename = $"agent-activity-{id}-{DateTime.UtcNow:yyyyMMdd}.csv";
        return File(bytes, "text/csv", filename);
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return '"' + value.Replace("\"", "\"\"") + '"';
        return value;
    }

    // POST /api/admin/portal-users
    [HttpPost]
    public async Task<IActionResult> Invite([FromBody] InvitePortalUserRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || string.IsNullOrWhiteSpace(request.Email))
            return BadRequest(new { error = "Full name and email are required." });

        if (request.PortalRole is not ("admin" or "support_agent"))
            return BadRequest(new { error = "portalRole must be 'admin' or 'support_agent'." });

        using var conn = dapperContext.CreateConnection();

        var actingRole = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT portal_role FROM public.admin_users WHERE id = @Id",
            new { Id = CurrentUserId });

        if (actingRole != "admin")
            return Forbid();

        var existing = await conn.QuerySingleOrDefaultAsync<Guid?>(
            "SELECT id FROM public.admin_users WHERE lower(email) = lower(@Email)",
            new { request.Email });

        if (existing is not null)
            return Conflict(new { error = "This email already has portal access." });

        var supabaseUrl    = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        var newUserId = await SendSupabaseInviteAsync(supabaseUrl, serviceRoleKey, request.Email, request.FullName, ct);
        if (newUserId is null)
            return BadRequest(new { error = "Could not send invite. Please try again." });

        await conn.ExecuteAsync(
            """
            INSERT INTO public.admin_users (id, full_name, email, portal_role, is_active, created_at, created_by)
            VALUES (@Id, @FullName, @Email, @PortalRole, false, now(), @CreatedBy)
            """,
            new { Id = newUserId, request.FullName, request.Email, request.PortalRole, CreatedBy = CurrentUserId });

        await auditService.LogAsync(new AuditEntry(
            Action: "PORTAL_USER_INVITED",
            EntityType: "PortalUser",
            EntityId: newUserId.Value,
            AfterSnapshot: new { request.FullName, request.Email, request.PortalRole }), ct);

        return Created(string.Empty, new { id = newUserId });
    }

    // POST /api/admin/portal-users/{id}/resend-invite
    [HttpPost("{id:guid}/resend-invite")]
    public async Task<IActionResult> ResendInvite(Guid id, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();

        var actingRole = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT portal_role FROM public.admin_users WHERE id = @Id",
            new { Id = CurrentUserId });

        if (actingRole != "admin")
            return Forbid();

        var target = await conn.QuerySingleOrDefaultAsync<(string Email, string FullName, bool IsActive, DateTime? LastLoginAt)?>(
            "SELECT email AS Email, full_name AS FullName, is_active AS IsActive, last_login_at AS LastLoginAt FROM public.admin_users WHERE id = @Id",
            new { Id = id });

        if (target is null)
            return NotFound();

        if (target.Value.IsActive || target.Value.LastLoginAt is not null)
            return BadRequest(new { error = "This agent has already accepted their invite." });

        var supabaseUrl    = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        var resent = await SendSupabaseInviteAsync(supabaseUrl, serviceRoleKey, target.Value.Email, target.Value.FullName, ct);
        if (resent is null)
            return BadRequest(new { error = "Could not resend invite. Please try again." });

        return NoContent();
    }

    private async Task<Guid?> SendSupabaseInviteAsync(
        string supabaseUrl, string serviceRoleKey, string email, string fullName, CancellationToken ct)
    {
        var payload = new { email, data = new { full_name = fullName } };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/invite");
        req.Headers.Add("apikey", serviceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var res = await httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            logger.LogError("Supabase invite failed for {Email}: {Status} {Body}", email, res.StatusCode, body);
            return null;
        }

        using var doc = JsonDocument.Parse(body);
        return Guid.Parse(doc.RootElement.GetProperty("id").GetString()!);
    }

    // POST /api/admin/portal-users/{id}/suspend
    [HttpPost("{id:guid}/suspend")]
    public async Task<IActionResult> Suspend(Guid id, [FromBody] SuspendPortalUserRequest request, CancellationToken ct)
    {
        if (id == CurrentUserId)
            return BadRequest(new { error = "You cannot suspend your own account." });

        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "A reason is required to suspend an agent." });

        using var conn = dapperContext.CreateConnection();

        var actingRole = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT portal_role FROM public.admin_users WHERE id = @Id",
            new { Id = CurrentUserId });

        if (actingRole != "admin")
            return Forbid();

        var target = await conn.QuerySingleOrDefaultAsync<bool?>(
            "SELECT is_active FROM public.admin_users WHERE id = @Id",
            new { Id = id });

        if (target is null)
            return NotFound();

        var rows = await conn.ExecuteAsync(
            """
            UPDATE public.admin_users
            SET is_active = false, suspension_reason = @Reason, suspended_at = now()
            WHERE id = @Id
            """,
            new { request.Reason, Id = id });

        if (rows == 0) return NotFound();

        var supabaseUrl    = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        await SignOutSupabaseUserAsync(supabaseUrl, serviceRoleKey, id, ct);
        await SetTechcoeurAdminClaimAsync(supabaseUrl, serviceRoleKey, id, grant: false, ct);

        await auditService.LogAsync(new AuditEntry(
            Action: "PORTAL_USER_SUSPENDED",
            EntityType: "PortalUser",
            EntityId: id,
            BeforeSnapshot: new { IsActive = target.Value },
            AfterSnapshot: new { IsActive = false, request.Reason }), ct);

        return Ok();
    }

    // POST /api/admin/portal-users/{id}/reinstate
    [HttpPost("{id:guid}/reinstate")]
    public async Task<IActionResult> Reinstate(Guid id, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();

        var actingRole = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT portal_role FROM public.admin_users WHERE id = @Id",
            new { Id = CurrentUserId });

        if (actingRole != "admin")
            return Forbid();

        var target = await conn.QuerySingleOrDefaultAsync<bool?>(
            "SELECT is_active FROM public.admin_users WHERE id = @Id",
            new { Id = id });

        if (target is null)
            return NotFound();

        var rows = await conn.ExecuteAsync(
            """
            UPDATE public.admin_users
            SET is_active = true, suspension_reason = NULL, suspended_at = NULL
            WHERE id = @Id
            """,
            new { Id = id });

        if (rows == 0) return NotFound();

        var supabaseUrl    = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        await SetTechcoeurAdminClaimAsync(supabaseUrl, serviceRoleKey, id, grant: true, ct);

        await auditService.LogAsync(new AuditEntry(
            Action: "PORTAL_USER_REINSTATED",
            EntityType: "PortalUser",
            EntityId: id,
            BeforeSnapshot: new { IsActive = target.Value },
            AfterSnapshot: new { IsActive = true }), ct);

        return Ok();
    }

    private async Task SignOutSupabaseUserAsync(string supabaseUrl, string serviceRoleKey, Guid userId, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/admin/users/{userId}/logout?scope=global");
        req.Headers.Add("apikey", serviceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
        req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        var res = await httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            logger.LogError("Supabase sign-out failed for {UserId}: {Status} {Body}", userId, res.StatusCode, body);
        }
    }

    private async Task SetTechcoeurAdminClaimAsync(string supabaseUrl, string serviceRoleKey, Guid userId, bool grant, CancellationToken ct)
    {
        var payload = new { app_metadata = new { techcoeur_admin = grant } };
        using var req = new HttpRequestMessage(HttpMethod.Put, $"{supabaseUrl}/auth/v1/admin/users/{userId}");
        req.Headers.Add("apikey", serviceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

        var res = await httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            logger.LogError("Supabase app_metadata update failed for {UserId}: {Status} {Body}", userId, res.StatusCode, body);
        }
    }
}
