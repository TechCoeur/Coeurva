using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.Controllers.Admin;
using Coeurva.Api.Data;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

public record WrongInfoRequest(Guid Token, string? Message);

[ApiController]
[Route("api/onboard")]
[AllowAnonymous]
public class OnboardingActionsController(
    AppDbContext db,
    DapperContext dapperContext,
    IConfiguration configuration,
    IEmailService emailService,
    HttpClient httpClient,
    ILogger<OnboardingActionsController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // GET /api/onboard/validate?token={token}
    // Used by the frontend cancel/wrong-info pages to verify the token and get tenant info.
    [HttpGet("validate")]
    public async Task<IActionResult> ValidateToken([FromQuery] Guid token, CancellationToken ct)
    {
        var tkn = await db.OnboardingTokens
            .Include(t => t.Tenant)
            .FirstOrDefaultAsync(t => t.Token == token, ct);

        if (tkn is null)               return NotFound(new { error = "Link not found." });
        if (tkn.UsedAt is not null)    return StatusCode(410, new { error = "This link has already been used." });
        if (tkn.ExpiresAt < DateTime.UtcNow) return StatusCode(410, new { error = "This link has expired." });

        using var conn = dapperContext.CreateConnection();
        var planTier = await conn.ExecuteScalarAsync<string>(
            "SELECT plan_tier FROM public.tenant_subscriptions WHERE tenant_id = @TenantId",
            new { TenantId = tkn.TenantId }) ?? "free";

        var ownerEmail = await conn.ExecuteScalarAsync<string>(
            "SELECT email FROM auth.users WHERE id = (SELECT owner_id FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tkn.TenantId }) ?? "";

        return Ok(new
        {
            action       = tkn.Action,
            businessName = tkn.Tenant.Name,
            email        = ownerEmail,
            phone        = tkn.Tenant.Phone,
            planTier,
        });
    }

    // POST /api/onboard/cancel?token={token}
    [HttpPost("cancel")]
    public async Task<IActionResult> CancelOnboarding([FromQuery] Guid token, CancellationToken ct)
    {
        var tkn = await db.OnboardingTokens
            .Include(t => t.Tenant)
            .FirstOrDefaultAsync(t => t.Token == token, ct);

        if (tkn is null)               return NotFound(new { error = "Link not found." });
        if (tkn.Action != "cancel")    return BadRequest(new { error = "Invalid link type." });
        if (tkn.UsedAt is not null)    return StatusCode(410, new { error = "This link has already been used." });
        if (tkn.ExpiresAt < DateTime.UtcNow) return StatusCode(410, new { error = "This link has expired." });

        var supabaseUrl    = configuration["SUPABASE_URL"]             ?? throw new InvalidOperationException("SUPABASE_URL not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"] ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY not configured.");

        var tenant   = tkn.Tenant;
        var ownerId  = tenant.OwnerId;

        // Mark token used before deleting (in case cascade removes it)
        tkn.UsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        // Delete Supabase auth user — must happen before DB cleanup (FK to auth.users)
        if (ownerId.HasValue)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Delete, $"{supabaseUrl}/auth/v1/admin/users/{ownerId}");
                req.Headers.Add("apikey", serviceRoleKey);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
                await httpClient.SendAsync(req, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete Supabase user {OwnerId} during onboarding cancellation", ownerId);
            }
        }

        // Delete tenant record — cascades to onboarding_tokens, onboarding_tickets, tenant_users, user_roles
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync("DELETE FROM public.tenant_users WHERE tenant_id = @TenantId", new { TenantId = tenant.Id });
        await conn.ExecuteAsync("DELETE FROM public.user_roles  WHERE tenant_id = @TenantId", new { TenantId = tenant.Id });
        await conn.ExecuteAsync("DELETE FROM public.tenants     WHERE id = @TenantId",         new { TenantId = tenant.Id });

        if (ownerId.HasValue)
            await conn.ExecuteAsync("DELETE FROM public.users WHERE id = @OwnerId", new { OwnerId = ownerId.Value });

        logger.LogInformation("Tenant {TenantId} cancelled onboarding and registration deleted", tenant.Id);
        return Ok(new { message = "Your registration has been cancelled and all data removed." });
    }

    // POST /api/onboard/wrong-info
    [HttpPost("wrong-info")]
    public async Task<IActionResult> ReportWrongInfo([FromBody] WrongInfoRequest request, CancellationToken ct)
    {
        var tkn = await db.OnboardingTokens
            .Include(t => t.Tenant)
            .FirstOrDefaultAsync(t => t.Token == request.Token, ct);

        if (tkn is null)                  return NotFound(new { error = "Link not found." });
        if (tkn.Action != "wrong_info")   return BadRequest(new { error = "Invalid link type." });
        if (tkn.UsedAt is not null)       return StatusCode(410, new { error = "This link has already been used." });
        if (tkn.ExpiresAt < DateTime.UtcNow) return StatusCode(410, new { error = "This link has expired." });

        var appUrl        = configuration["APP_URL"] ?? "https://app.coeurva.com";
        var engineerEmail = tkn.Tenant.OnboardedByEmail ?? configuration["SUPPORT_EMAIL"] ?? "support@coeurva.com";

        // Mark token used
        tkn.UsedAt = DateTime.UtcNow;

        // Create support ticket
        db.OnboardingTickets.Add(new Entities.OnboardingTicket
        {
            TenantId        = tkn.TenantId,
            AssignedToEmail = engineerEmail,
            Message         = request.Message?.Trim(),
            Status          = "open",
        });

        await db.SaveChangesAsync(ct);

        // Notify the engineer
        try
        {
            using var conn = dapperContext.CreateConnection();
            var ownerEmail = await conn.ExecuteScalarAsync<string>(
                "SELECT email FROM auth.users WHERE id = (SELECT owner_id FROM public.tenants WHERE id = @TenantId)",
                new { TenantId = tkn.TenantId }) ?? "";

            await emailService.SendAsync(new EmailMessage(
                To:       engineerEmail,
                Subject:  $"Support ticket: Wrong information reported for {tkn.Tenant.Name}",
                HtmlBody: BuildTicketEmail(tkn.Tenant.Name, ownerEmail, tkn.Tenant.Phone, request.Message, appUrl)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ticket created but engineer notification email failed for tenant {TenantId}", tkn.TenantId);
        }

        logger.LogInformation(
            "Wrong-info ticket created for tenant {TenantId}, assigned to {Engineer}",
            tkn.TenantId, engineerEmail);

        return Ok(new { message = "Your report has been submitted. Our support team will review it and reach out shortly." });
    }

    private static string BuildTicketEmail(string businessName, string ownerEmail, string? phone, string? message, string appUrl) => $"""
        <div style="font-family:sans-serif;max-width:560px;margin:0 auto;padding:40px 24px;color:#374151">
          <div style="margin-bottom:24px">
            <span style="font-size:22px;font-weight:700;color:#14408C">Coeurva</span>
            <span style="font-size:13px;color:#6b7280;margin-left:10px">Support Portal</span>
          </div>

          <div style="background:#fff7ed;border:1px solid #fed7aa;border-radius:10px;padding:16px 20px;margin-bottom:24px">
            <p style="margin:0;font-weight:700;color:#c2410c">New Support Ticket — Wrong Information Reported</p>
          </div>

          <p style="color:#374151;margin:0 0 20px">
            A tenant you registered has reported that their account information is incorrect.
          </p>

          <div style="background:#f9fafb;border-radius:10px;padding:20px;margin-bottom:24px">
            <table style="width:100%;font-size:14px;border-collapse:collapse">
              <tr><td style="color:#6b7280;padding:4px 0;width:130px">Business</td><td style="color:#1C2A4A;font-weight:600">{businessName}</td></tr>
              <tr><td style="color:#6b7280;padding:4px 0">Email</td><td style="color:#1C2A4A">{ownerEmail}</td></tr>
              {(phone is not null ? $"<tr><td style=\"color:#6b7280;padding:4px 0\">Phone</td><td style=\"color:#1C2A4A\">{phone}</td></tr>" : "")}
            </table>
          </div>

          {(string.IsNullOrWhiteSpace(message) ? "" : $"""
          <div style="background:#fefce8;border:1px solid #fde68a;border-radius:8px;padding:16px;margin-bottom:24px">
            <p style="font-weight:600;color:#92400e;margin:0 0 6px;font-size:13px">Tenant's note</p>
            <p style="margin:0;color:#374151">{message}</p>
          </div>
          """)}

          <a href="{appUrl}/admin/onboarding-tickets"
             style="display:inline-block;background:#14408C;color:white;padding:12px 24px;
                    border-radius:7px;text-decoration:none;font-weight:600;font-size:14px">
            View Ticket in Admin Portal
          </a>

          <p style="color:#9ca3af;font-size:12px;border-top:1px solid #e5e7eb;padding-top:20px;margin-top:24px">
            This ticket was automatically generated by the Coeurva onboarding system.
          </p>
        </div>
        """;
}
