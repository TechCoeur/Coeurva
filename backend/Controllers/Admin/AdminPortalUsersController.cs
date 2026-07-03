using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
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

        var supabaseUrl    = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        var payload = new { email = request.Email, data = new { full_name = request.FullName } };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/invite");
        req.Headers.Add("apikey", serviceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var res = await httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            logger.LogError("Supabase invite failed for {Email}: {Status} {Body}", request.Email, res.StatusCode, body);
            return BadRequest(new { error = "Could not send invite. The email may already be in use." });
        }

        using var doc = JsonDocument.Parse(body);
        var newUserId = Guid.Parse(doc.RootElement.GetProperty("id").GetString()!);

        await conn.ExecuteAsync(
            """
            INSERT INTO public.admin_users (id, full_name, email, portal_role, is_active, created_at, created_by)
            VALUES (@Id, @FullName, @Email, @PortalRole, true, now(), @CreatedBy)
            """,
            new { Id = newUserId, request.FullName, request.Email, request.PortalRole, CreatedBy = CurrentUserId });

        return Created(string.Empty, new { id = newUserId });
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
