using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Team;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/team")]
[Authorize]
public class TeamController(
    AppDbContext db,
    ITenantContext tenantContext,
    IAuditService auditService,
    IEmailService emailService,
    IConfiguration configuration,
    HttpClient httpClient,
    ILogger<TeamController> logger,
    IEmailSendGuard? emailSendGuard = null) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // GET /api/team/members
    [HttpGet("members")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> ListMembers(CancellationToken ct)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var members = await db.TenantUsers
            .Where(tu => tu.TenantId == tenant.Id)
            .Include(tu => tu.User)
            .OrderBy(tu => tu.CreatedAt)
            .Select(tu => new TeamMemberResponse(
                tu.UserId,
                tu.User.Email,
                tu.User.FullName,
                tu.User.AvatarUrl,
                tu.Role.ToString().ToLowerInvariant(),
                tu.CreatedAt))
            .ToListAsync(ct);

        return Ok(members);
    }

    // DELETE /api/team/members/{userId}
    [HttpDelete("members/{userId:guid}")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> RemoveMember(Guid userId, CancellationToken ct)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var member = await db.TenantUsers
            .Include(tu => tu.User)
            .FirstOrDefaultAsync(tu => tu.TenantId == tenant.Id && tu.UserId == userId, ct);

        if (member is null) return NotFound(new { error = "Member not found." });

        // Prevent removing the sole Owner
        if (member.Role == Role.Owner)
        {
            var ownerCount = await db.TenantUsers
                .CountAsync(tu => tu.TenantId == tenant.Id && tu.Role == Role.Owner, ct);

            if (ownerCount <= 1)
                return BadRequest(new { error = "Cannot remove the sole Owner. Transfer ownership first." });
        }

        var memberEmail = member.User.Email;
        var memberName  = member.User.FullName;

        db.TenantUsers.Remove(member);
        await db.SaveChangesAsync(ct);

        // Also remove from user_roles (legacy join table)
        var legacyRole = await db.UserRoles
            .FirstOrDefaultAsync(r => r.UserId == userId && r.TenantId == tenant.Id, ct);
        if (legacyRole is not null)
        {
            db.UserRoles.Remove(legacyRole);
            await db.SaveChangesAsync(ct);
        }

        // Revoke Supabase sessions
        var supabaseUrl     = configuration["SUPABASE_URL"];
        var serviceRoleKey  = configuration["SUPABASE_SERVICE_ROLE_KEY"];

        if (!string.IsNullOrEmpty(supabaseUrl) && !string.IsNullOrEmpty(serviceRoleKey))
        {
            try
            {
                using var logoutReq = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"{supabaseUrl}/auth/v1/admin/users/{userId}/logout");
                logoutReq.Headers.Add("apikey", serviceRoleKey);
                logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
                logoutReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                await httpClient.SendAsync(logoutReq, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to revoke sessions for removed member {UserId}", userId);
            }
        }

        // Send access revocation email
        try
        {
            await emailService.SendAsync(new EmailMessage(
                To:       memberEmail,
                Subject:  $"Your access to {tenant.Name} on Coeurva has been removed",
                HtmlBody: BuildRemovalEmail(tenant.Name, memberName)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Member removed but revocation email failed for {Email}", memberEmail);
        }

        await auditService.LogAsync(new AuditEntry(
            Action:        "member.removed",
            EntityType:    "TenantUser",
            EntityId:      userId,
            BeforeSnapshot: new { email = memberEmail, member.Role }
        ), ct);

        logger.LogInformation(
            "Member {UserId} removed from tenant {TenantId}", userId, tenant.Id);

        return NoContent();
    }

    // POST /api/team/invitations
    [HttpPost("invitations")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> CreateInvitation(
        [FromBody] CreateInvitationRequest request,
        CancellationToken ct)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        if (string.IsNullOrWhiteSpace(request.Email))
            return BadRequest(new { error = "Email is required." });

        if (!Enum.TryParse<Role>(request.Role, ignoreCase: true, out var role))
            return BadRequest(new { error = "Invalid role. Must be one of: owner, accountant, staff, viewer." });

        var inviterIdStr = User.FindFirst("sub")?.Value;
        Guid? inviterId = Guid.TryParse(inviterIdStr, out var g) ? g : null;

        // A double-click / retried request must not cancel the first invite (whose link was just emailed) and send a second (CRVA-91).
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var emailClaimed = emailSendGuard is null || await emailSendGuard.TryClaimAsync(
            tenant.Id, EmailTypes.TeamInvite, tenant.Id.ToString(), normalizedEmail, EmailSendGuard.DefaultWindow, ct: ct);
        if (!emailClaimed)
        {
            var pending = await db.TenantInvites
                .Where(i => i.TenantId == tenant.Id && i.Email == normalizedEmail && i.Status == "pending")
                .OrderByDescending(i => i.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (pending is not null)
                return Ok(ToResponse(pending));
        }

        // Cancel any existing pending invite for this email+tenant
        var existing = await db.TenantInvites
            .Where(i => i.TenantId == tenant.Id && i.Email == request.Email && i.Status == "pending")
            .ToListAsync(ct);
        foreach (var old in existing) old.Status = "cancelled";

        var invite = new TenantInvite
        {
            TenantId  = tenant.Id,
            Email     = request.Email.Trim().ToLowerInvariant(),
            Role      = role,
            Token     = Guid.NewGuid(),
            Status    = "pending",
            InvitedBy = inviterId,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
        };

        db.TenantInvites.Add(invite);
        await db.SaveChangesAsync(ct);

        var appUrl = configuration["APP_URL"] ?? "https://app.coeurva.com";
        var acceptLink = $"{appUrl}/join?token={invite.Token}";

        try
        {
            await emailService.SendAsync(new EmailMessage(
                To:       invite.Email,
                Subject:  $"You've been invited to join {tenant.Name} on Coeurva",
                HtmlBody: BuildInviteEmail(tenant.Name, invite.Role.ToString(), acceptLink)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Invitation created but email failed to send for {Email}", invite.Email);
            if (emailSendGuard is not null)
                await emailSendGuard.ReleaseAsync(tenant.Id, EmailTypes.TeamInvite, tenant.Id.ToString(), invite.Email, CancellationToken.None);
        }

        await auditService.LogAsync(new AuditEntry(
            Action:        "member.invited",
            EntityType:    "TenantInvite",
            EntityId:      invite.Id,
            AfterSnapshot: new { invite.Email, Role = invite.Role.ToString() }
        ), ct);

        logger.LogInformation(
            "Invitation {InviteId} created for {Email} (role: {Role}) in tenant {TenantId}",
            invite.Id, invite.Email, invite.Role, tenant.Id);

        return CreatedAtAction(nameof(CreateInvitation), ToResponse(invite));
    }

    // DELETE /api/team/invitations/{id}
    [HttpDelete("invitations/{id:guid}")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> CancelInvitation(Guid id, CancellationToken ct)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var invite = await db.TenantInvites
            .FirstOrDefaultAsync(i => i.Id == id && i.TenantId == tenant.Id, ct);

        if (invite is null) return NotFound();
        if (invite.Status != "pending") return Conflict(new { error = "Invitation is not pending." });

        invite.Status = "cancelled";
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    // GET /api/team/invitations
    [HttpGet("invitations")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> ListInvitations(CancellationToken ct)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var invites = await db.TenantInvites
            .Where(i => i.TenantId == tenant.Id && i.Status == "pending")
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(ct);

        return Ok(invites.Select(ToResponse));
    }

    private static InvitationResponse ToResponse(TenantInvite i) => new(
        i.Id, i.TenantId, i.Email, i.Role.ToString().ToLowerInvariant(),
        i.Status, i.InvitedBy, i.ExpiresAt, i.CreatedAt);

    private static string BuildRemovalEmail(string tenantName, string memberName) => $"""
        <div style="font-family:sans-serif;max-width:520px;margin:0 auto;padding:32px 16px">
          <h2 style="color:#14408C;margin-bottom:8px">Access removed</h2>
          <p style="color:#555;margin-bottom:24px">
            Hi {memberName}, your access to <strong>{tenantName}</strong> on Coeurva has been removed.
            If you believe this was a mistake, please contact the account owner.
          </p>
          <p style="color:#888;font-size:12px;margin-top:24px">
            You can no longer log in to this workspace. Your personal data has been retained per our privacy policy.
          </p>
        </div>
        """;

    private static string BuildInviteEmail(string tenantName, string role, string acceptLink) => $"""
        <div style="font-family:sans-serif;max-width:520px;margin:0 auto;padding:32px 16px">
          <h2 style="color:#14408C;margin-bottom:8px">You've been invited to Coeurva</h2>
          <p style="color:#555;margin-bottom:24px">
            You've been invited to join <strong>{tenantName}</strong> as a <strong>{role}</strong>.
          </p>
          <a href="{acceptLink}"
             style="display:inline-block;background:#14408C;color:white;padding:12px 24px;
                    border-radius:6px;text-decoration:none;font-weight:600">
            Accept invitation
          </a>
          <p style="color:#888;font-size:12px;margin-top:24px">
            This link expires in 7 days. If you didn't expect this invitation, you can ignore this email.
          </p>
        </div>
        """;
}

/// <summary>Public endpoints for the invitation acceptance flow.</summary>
[ApiController]
[Route("api/join")]
public class JoinController(
    AppDbContext db,
    IConfiguration configuration,
    HttpClient httpClient,
    ILogger<JoinController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // GET /api/join?token={token}
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetInvitationDetails([FromQuery] Guid token, CancellationToken ct)
    {
        var invite = await db.TenantInvites
            .Include(i => i.Tenant)
            .FirstOrDefaultAsync(i => i.Token == token, ct);

        if (invite is null) return NotFound(new { error = "Invitation not found." });

        if (invite.Status != "pending")
            return StatusCode(410, new { error = "Invitation has already been used or cancelled." });

        if (invite.ExpiresAt < DateTime.UtcNow)
            return StatusCode(410, new { error = "Invitation has expired." });

        return Ok(new JoinDetailsResponse(
            Email:      invite.Email,
            Role:       invite.Role.ToString().ToLowerInvariant(),
            TenantName: invite.Tenant.Name));
    }

    // POST /api/join/accept
    [HttpPost("accept")]
    [AllowAnonymous]
    public async Task<IActionResult> AcceptInvitation(
        [FromBody] AcceptInvitationRequest request,
        CancellationToken ct)
    {
        var invite = await db.TenantInvites
            .Include(i => i.Tenant)
            .FirstOrDefaultAsync(i => i.Token == request.Token, ct);

        if (invite is null) return NotFound(new { error = "Invitation not found." });

        if (invite.Status != "pending")
            return StatusCode(410, new { error = "Invitation has already been used or cancelled." });

        if (invite.ExpiresAt < DateTime.UtcNow)
            return StatusCode(410, new { error = "Invitation has expired." });

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            return BadRequest(new { error = "Password must be at least 8 characters." });

        // Create Supabase Auth user via admin API
        var supabaseUrl = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

        Guid newUserId;
        try
        {
            var adminPayload = new
            {
                email             = invite.Email,
                password          = request.Password,
                email_confirm     = true,
                user_metadata     = new { full_name = request.FullName ?? string.Empty }
            };

            var json    = JsonSerializer.Serialize(adminPayload, JsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/admin/users");
            req.Content = content;
            req.Headers.Add("apikey", serviceRoleKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);

            var res  = await httpClient.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);

            if (!res.IsSuccessStatusCode)
            {
                var err = JsonSerializer.Deserialize<JsonElement>(body);
                var msg = err.TryGetProperty("msg", out var m) ? m.GetString()
                        : err.TryGetProperty("message", out var m2) ? m2.GetString()
                        : "Failed to create user account.";
                return StatusCode((int)res.StatusCode, new { error = msg });
            }

            var userEl = JsonSerializer.Deserialize<JsonElement>(body);
            newUserId = Guid.Parse(userEl.GetProperty("id").GetString()!);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            logger.LogError(ex, "Failed to create Supabase user for invitation {InviteId}", invite.Id);
            return StatusCode(502, new { error = "Failed to create user account." });
        }

        // Insert into user_roles
        db.UserRoles.Add(new UserRole
        {
            UserId   = newUserId,
            TenantId = invite.TenantId,
            Role     = invite.Role,
        });

        invite.Status = "accepted";
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Invitation {InviteId} accepted — user {UserId} joined tenant {TenantId} as {Role}",
            invite.Id, newUserId, invite.TenantId, invite.Role);

        // Sign in to get session tokens
        try
        {
            var supabaseAnonKey = configuration["SUPABASE_ANON_KEY"]
                ?? throw new InvalidOperationException("SUPABASE_ANON_KEY is not configured.");

            var loginPayload = new { email = invite.Email, password = request.Password };
            var loginJson    = JsonSerializer.Serialize(loginPayload, JsonOptions);
            var loginContent = new StringContent(loginJson, Encoding.UTF8, "application/json");

            using var loginReq = new HttpRequestMessage(
                HttpMethod.Post, $"{supabaseUrl}/auth/v1/token?grant_type=password");
            loginReq.Content = loginContent;
            loginReq.Headers.Add("apikey", supabaseAnonKey);
            loginReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", supabaseAnonKey);

            var loginRes  = await httpClient.SendAsync(loginReq, ct);
            var loginBody = await loginRes.Content.ReadAsStringAsync(ct);

            if (loginRes.IsSuccessStatusCode)
            {
                var session = JsonSerializer.Deserialize<JsonElement>(loginBody);
                return Ok(new
                {
                    accessToken  = session.GetProperty("access_token").GetString(),
                    refreshToken = session.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null,
                    tenantSlug   = invite.Tenant.Slug,
                    tenantName   = invite.Tenant.Name,
                });
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Account created but auto-login failed for invitation {InviteId}", invite.Id);
        }

        // Account created but auto-login failed — tell client to log in manually
        return Ok(new { message = "Account created. Please log in.", tenantSlug = invite.Tenant.Slug });
    }
}
