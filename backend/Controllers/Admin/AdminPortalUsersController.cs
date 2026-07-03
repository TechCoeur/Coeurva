using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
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
    string? CreatedByName);

public record InvitePortalUserRequest(string FullName, string Email, string PortalRole);
public record SetPortalUserStatusRequest(bool IsActive);

[ApiController]
[Route("api/admin/portal-users")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminPortalUsersController(
    DapperContext dapperContext,
    IConfiguration configuration,
    HttpClient httpClient,
    IAuditService auditService,
    ILogger<AdminPortalUsersController> logger) : ControllerBase
{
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
                creator.full_name   AS CreatedByName
            FROM public.admin_users u
            LEFT JOIN public.admin_users creator ON creator.id = u.created_by
            ORDER BY u.created_at ASC
            """);

        return Ok(results);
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

    // PATCH /api/admin/portal-users/{id}/status
    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] SetPortalUserStatusRequest request)
    {
        if (id == CurrentUserId)
            return BadRequest(new { error = "You cannot change your own status." });

        using var conn = dapperContext.CreateConnection();

        var actingRole = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT portal_role FROM public.admin_users WHERE id = @Id",
            new { Id = CurrentUserId });

        if (actingRole != "admin")
            return Forbid();

        var rows = await conn.ExecuteAsync(
            "UPDATE public.admin_users SET is_active = @IsActive WHERE id = @Id",
            new { request.IsActive, Id = id });

        if (rows == 0) return NotFound();

        return NoContent();
    }
}
