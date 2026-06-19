using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record TenantSearchResult(
    Guid TenantId,
    string BusinessName,
    string? OwnerEmail,
    string? PlanTier,
    bool IsActive,
    DateTime CreatedAt,
    int UserCount);

public record TenantProfileResult(
    Guid TenantId,
    string BusinessName,
    string? OwnerEmail,
    bool IsActive,
    string? SuspensionReason,
    DateTime? SuspendedAt,
    DateTime CreatedAt,
    // subscription
    string? PlanTier,
    string? PayMongoSubscriptionId,
    string? SubscriptionStatus,
    DateTime? NextBillingDate,
    decimal? NextBillingAmountPhp,
    // usage
    int UserCount,
    int SeatLimit,
    int InvoiceCount);

public record PlanHistoryEntry(
    string PlanTier,
    DateTime StartedAt,
    DateTime? EndedAt);

public record BillingTransactionEntry(
    Guid TransactionId,
    decimal AmountPhp,
    string Status,
    DateTime ProcessedAt,
    string? PayMongoPaymentId);

public record ActivityLogEntry(
    Guid Id,
    Guid? SubAccountId,
    Guid? UserId,
    string Action,
    string EntityType,
    Guid EntityId,
    string? BeforeSnapshot,
    string? AfterSnapshot,
    string? IpAddress,
    DateTime CreatedAt,
    string? PerformerName,
    string? PerformerEmail);

public record TenantUserEntry(
    Guid UserId,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    DateTime? LastLoginAt,
    DateTime CreatedAt);

public record OnboardTenantRequest(
    string FirstName,
    string LastName,
    string Email,
    string? Phone,
    string BusinessName,
    string PlanTier = "free");

public record OnboardingTicketRow(
    Guid TicketId,
    Guid TenantId,
    string BusinessName,
    string OwnerEmail,
    string AssignedToEmail,
    string? Message,
    string Status,
    DateTime CreatedAt,
    DateTime? ResolvedAt);

public record ResolveTicketRequest(
    string FirstName,
    string LastName,
    string? Phone,
    string BusinessName,
    string PlanTier);

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminTenantsController(
    DapperContext dapperContext,
    AppDbContext db,
    IConfiguration configuration,
    IEmailService emailService,
    HttpClient httpClient,
    ILogger<AdminTenantsController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [HttpPost("tenants/onboard")]
    public async Task<IActionResult> OnboardTenant(
        [FromBody] OnboardTenantRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.FirstName))    return BadRequest(new { error = "First name is required." });
        if (string.IsNullOrWhiteSpace(request.LastName))     return BadRequest(new { error = "Last name is required." });
        if (string.IsNullOrWhiteSpace(request.Email))        return BadRequest(new { error = "Email is required." });
        if (string.IsNullOrWhiteSpace(request.BusinessName)) return BadRequest(new { error = "Business name is required." });

        var validPlans = new[] { "free", "starter", "pro", "business", "enterprise" };
        var planTier   = request.PlanTier?.ToLowerInvariant() ?? "free";
        if (!validPlans.Contains(planTier)) return BadRequest(new { error = "Invalid plan tier." });

        var supabaseUrl    = configuration["SUPABASE_URL"]             ?? throw new InvalidOperationException("SUPABASE_URL not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"] ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY not configured.");
        var appUrl         = configuration["APP_URL"] ?? "https://app.coeurva.com";

        var fullName       = $"{request.FirstName.Trim()} {request.LastName.Trim()}";
        var email          = request.Email.Trim().ToLowerInvariant();
        var engineerEmail  = User.FindFirst("email")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? "";

        // 1. Create Supabase auth user
        Guid ownerId;
        try
        {
            var createPayload = new { email, email_confirm = true, user_metadata = new { full_name = fullName } };
            var json    = JsonSerializer.Serialize(createPayload, JsonOptions);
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
                if ((int)res.StatusCode == 422 && msg?.Contains("already registered", StringComparison.OrdinalIgnoreCase) == true)
                    return Conflict(new { error = "A user with this email address already exists." });
                return StatusCode((int)res.StatusCode, new { error = msg });
            }
            var userEl = JsonSerializer.Deserialize<JsonElement>(body);
            ownerId = Guid.Parse(userEl.GetProperty("id").GetString()!);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            logger.LogError(ex, "Failed to create Supabase user during admin onboarding for {Email}", email);
            return StatusCode(502, new { error = "Failed to create user account. Please try again." });
        }

        // 2. Generate password-setup link
        string? setupLink = null;
        try
        {
            var linkPayload = new { type = "recovery", email, redirect_to = $"{appUrl}/onboarding" };
            var json    = JsonSerializer.Serialize(linkPayload, JsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/admin/generate_link");
            req.Content = content;
            req.Headers.Add("apikey", serviceRoleKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);

            var res  = await httpClient.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode)
            {
                var linkEl = JsonSerializer.Deserialize<JsonElement>(body);
                setupLink = linkEl.TryGetProperty("action_link", out var al) ? al.GetString() : null;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not generate setup link for {Email}", email);
        }

        // 3. Insert tenant, user, roles, subscription, and action tokens
        var tenantId = Guid.NewGuid();
        var slug     = GenerateSlug(request.BusinessName, tenantId);
        var now      = DateTime.UtcNow;

        using var conn = dapperContext.CreateConnection();

        await conn.ExecuteAsync("""
            INSERT INTO public.tenants
                (id, name, slug, owner_id, phone, default_currency, is_active, onboarding_completed, onboarded_by_email, created_at, updated_at)
            VALUES (@Id, @Name, @Slug, @OwnerId, @Phone, 'PHP', TRUE, FALSE, @OnboardedBy, @Now, @Now)
            """,
            new { Id = tenantId, Name = request.BusinessName, Slug = slug, OwnerId = ownerId, Phone = request.Phone, OnboardedBy = engineerEmail, Now = now });

        await conn.ExecuteAsync("""
            INSERT INTO public.users (id, email, full_name, is_active, created_at, updated_at)
            VALUES (@Id, @Email, @FullName, TRUE, @Now, @Now)
            ON CONFLICT (id) DO UPDATE SET full_name = EXCLUDED.full_name, updated_at = EXCLUDED.updated_at
            """,
            new { Id = ownerId, Email = email, FullName = fullName, Now = now });

        await conn.ExecuteAsync("""
            INSERT INTO public.tenant_users (id, tenant_id, user_id, role, is_active, created_at, updated_at)
            VALUES (gen_random_uuid(), @TenantId, @UserId, 'Owner', TRUE, @Now, @Now)
            """,
            new { TenantId = tenantId, UserId = ownerId, Now = now });

        await conn.ExecuteAsync("""
            INSERT INTO public.user_roles (id, user_id, tenant_id, role, created_at, updated_at)
            VALUES (gen_random_uuid(), @UserId, @TenantId, 'Owner', @Now, @Now)
            """,
            new { UserId = ownerId, TenantId = tenantId, Now = now });

        await conn.ExecuteAsync("""
            INSERT INTO public.tenant_subscriptions (id, tenant_id, plan_tier, status, created_at, updated_at)
            VALUES (gen_random_uuid(), @TenantId, @PlanTier, 'active', @Now, @Now)
            ON CONFLICT (tenant_id) DO UPDATE SET plan_tier = EXCLUDED.plan_tier, updated_at = EXCLUDED.updated_at
            """,
            new { TenantId = tenantId, PlanTier = planTier, Now = now });

        var cancelToken    = Guid.NewGuid();
        var wrongInfoToken = Guid.NewGuid();
        var expiresAt      = now.AddDays(7);

        await conn.ExecuteAsync("""
            INSERT INTO public.onboarding_tokens (id, tenant_id, token, action, expires_at, created_at, updated_at)
            VALUES (gen_random_uuid(), @TenantId, @Token, @Action, @ExpiresAt, @Now, @Now)
            """,
            new[] {
                new { TenantId = tenantId, Token = cancelToken,    Action = "cancel",     ExpiresAt = expiresAt, Now = now },
                new { TenantId = tenantId, Token = wrongInfoToken, Action = "wrong_info",  ExpiresAt = expiresAt, Now = now },
            });

        logger.LogInformation(
            "Admin onboarded tenant {TenantId} ({Plan}) for {Email}", tenantId, planTier, email);

        // 4. Send welcome email
        try
        {
            var cancelLink    = $"{appUrl}/onboard/cancel?token={cancelToken}";
            var wrongInfoLink = $"{appUrl}/onboard/wrong-info?token={wrongInfoToken}";
            await emailService.SendAsync(new EmailMessage(
                To:       email,
                Subject:  $"Welcome to Coeurva, {request.FirstName}!",
                HtmlBody: BuildWelcomeEmail(
                    request.FirstName, request.BusinessName,
                    email, request.Phone,
                    planTier, setupLink,
                    cancelLink, wrongInfoLink, appUrl)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Tenant {TenantId} created but welcome email failed for {Email}", tenantId, email);
        }

        return Ok(new { tenantId, message = "Tenant onboarded and welcome email sent." });
    }

    // ── Onboarding tickets ────────────────────────────────────────────────────

    [HttpGet("onboarding-tickets")]
    public async Task<IActionResult> ListOnboardingTickets([FromQuery] string? status = "open")
    {
        using var conn = dapperContext.CreateConnection();

        var rows = await conn.QueryAsync<OnboardingTicketRow>("""
            SELECT
                ot.id               AS TicketId,
                ot.tenant_id        AS TenantId,
                t.name              AS BusinessName,
                u.email             AS OwnerEmail,
                ot.assigned_to_email AS AssignedToEmail,
                ot.message          AS Message,
                ot.status           AS Status,
                ot.created_at       AS CreatedAt,
                ot.resolved_at      AS ResolvedAt
            FROM public.onboarding_tickets ot
            JOIN public.tenants t ON t.id = ot.tenant_id
            LEFT JOIN auth.users u ON u.id = t.owner_id
            WHERE (@Status IS NULL OR ot.status = @Status)
            ORDER BY ot.created_at DESC
            LIMIT 100
            """,
            new { Status = status });

        return Ok(rows);
    }

    [HttpGet("onboarding-tickets/{ticketId:guid}")]
    public async Task<IActionResult> GetOnboardingTicket(Guid ticketId)
    {
        using var conn = dapperContext.CreateConnection();

        var row = await conn.QuerySingleOrDefaultAsync<dynamic>("""
            SELECT
                ot.id                   AS TicketId,
                ot.tenant_id            AS TenantId,
                t.name                  AS BusinessName,
                t.phone                 AS Phone,
                u.email                 AS OwnerEmail,
                ot.assigned_to_email    AS AssignedToEmail,
                ot.message              AS Message,
                ot.status               AS Status,
                ot.created_at           AS CreatedAt,
                ot.resolved_at          AS ResolvedAt,
                s.plan_tier             AS PlanTier,
                pu.full_name            AS FullName
            FROM public.onboarding_tickets ot
            JOIN public.tenants t ON t.id = ot.tenant_id
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.users pu ON pu.id = t.owner_id
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = ot.tenant_id
            WHERE ot.id = @TicketId
            """,
            new { TicketId = ticketId });

        if (row is null) return NotFound(new { error = "Ticket not found." });

        return Ok(row);
    }

    [HttpPost("onboarding-tickets/{ticketId:guid}/resolve")]
    public async Task<IActionResult> ResolveOnboardingTicket(
        Guid ticketId,
        [FromBody] ResolveTicketRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BusinessName)) return BadRequest(new { error = "Business name is required." });

        var ticket = await db.OnboardingTickets.Include(t => t.Tenant).FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null)    return NotFound(new { error = "Ticket not found." });
        if (ticket.Status != "open") return Conflict(new { error = "Ticket is already resolved." });

        var supabaseUrl    = configuration["SUPABASE_URL"]             ?? throw new InvalidOperationException("SUPABASE_URL not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"] ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY not configured.");
        var appUrl         = configuration["APP_URL"] ?? "https://app.coeurva.com";

        var validPlans = new[] { "free", "starter", "pro", "business", "enterprise" };
        var planTier   = request.PlanTier?.ToLowerInvariant() ?? "free";
        if (!validPlans.Contains(planTier)) return BadRequest(new { error = "Invalid plan tier." });

        var now      = DateTime.UtcNow;
        var tenantId = ticket.TenantId;

        // Update tenant info
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync("""
            UPDATE public.tenants
            SET name = @Name, phone = @Phone, updated_at = @Now
            WHERE id = @TenantId
            """,
            new { Name = request.BusinessName, Phone = request.Phone, TenantId = tenantId, Now = now });

        await conn.ExecuteAsync("""
            UPDATE public.tenant_subscriptions
            SET plan_tier = @PlanTier, updated_at = @Now
            WHERE tenant_id = @TenantId
            """,
            new { PlanTier = planTier, TenantId = tenantId, Now = now });

        // Get owner email for the new welcome email
        var ownerEmail = await conn.ExecuteScalarAsync<string>(
            "SELECT email FROM auth.users WHERE id = (SELECT owner_id FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId }) ?? "";

        // Invalidate existing action tokens and create new ones
        await conn.ExecuteAsync(
            "UPDATE public.onboarding_tokens SET used_at = @Now, updated_at = @Now WHERE tenant_id = @TenantId AND used_at IS NULL",
            new { TenantId = tenantId, Now = now });

        var cancelToken    = Guid.NewGuid();
        var wrongInfoToken = Guid.NewGuid();
        var expiresAt      = now.AddDays(7);

        await conn.ExecuteAsync("""
            INSERT INTO public.onboarding_tokens (id, tenant_id, token, action, expires_at, created_at, updated_at)
            VALUES (gen_random_uuid(), @TenantId, @Token, @Action, @ExpiresAt, @Now, @Now)
            """,
            new[] {
                new { TenantId = tenantId, Token = cancelToken,    Action = "cancel",    ExpiresAt = expiresAt, Now = now },
                new { TenantId = tenantId, Token = wrongInfoToken, Action = "wrong_info", ExpiresAt = expiresAt, Now = now },
            });

        // Mark ticket resolved
        ticket.Status     = "resolved";
        ticket.ResolvedAt = now;
        await db.SaveChangesAsync(ct);

        // Generate new password-setup link
        string? setupLink = null;
        try
        {
            var linkPayload = new { type = "recovery", email = ownerEmail, redirect_to = $"{appUrl}/onboarding" };
            var json    = JsonSerializer.Serialize(linkPayload, JsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}/auth/v1/admin/generate_link");
            req.Content = content;
            req.Headers.Add("apikey", serviceRoleKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
            var res  = await httpClient.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode)
            {
                var linkEl = JsonSerializer.Deserialize<JsonElement>(body);
                setupLink = linkEl.TryGetProperty("action_link", out var al) ? al.GetString() : null;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not generate setup link after ticket resolution for tenant {TenantId}", tenantId);
        }

        // Get updated full name
        var fullName  = await conn.ExecuteScalarAsync<string>(
            "SELECT full_name FROM public.users WHERE id = (SELECT owner_id FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId }) ?? "";
        var firstName = fullName.Split(' ').FirstOrDefault() ?? fullName;

        try
        {
            var cancelLink    = $"{appUrl}/onboard/cancel?token={cancelToken}";
            var wrongInfoLink = $"{appUrl}/onboard/wrong-info?token={wrongInfoToken}";
            await emailService.SendAsync(new EmailMessage(
                To:       ownerEmail,
                Subject:  $"Your Coeurva account has been updated, {firstName}!",
                HtmlBody: BuildWelcomeEmail(
                    firstName, request.BusinessName,
                    ownerEmail, request.Phone,
                    planTier, setupLink,
                    cancelLink, wrongInfoLink, appUrl,
                    isResend: true)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ticket {TicketId} resolved but re-send email failed", ticketId);
        }

        logger.LogInformation("Onboarding ticket {TicketId} resolved for tenant {TenantId}", ticketId, tenantId);
        return Ok(new { message = "Ticket resolved and updated email sent to tenant." });
    }

    // ── Email templates ───────────────────────────────────────────────────────

    private static string PlanLabel(string tier) => tier.ToLowerInvariant() switch
    {
        "starter"    => "Starter",
        "pro"        => "Pro",
        "business"   => "Business",
        "enterprise" => "Enterprise",
        _            => "Free",
    };

    internal static string BuildWelcomeEmail(
        string firstName, string businessName,
        string email, string? phone,
        string planTier, string? setupLink,
        string cancelLink, string wrongInfoLink, string appUrl,
        bool isResend = false)
    {
        var planLabel  = PlanLabel(planTier);
        var headingMsg = isResend
            ? $"Your account has been updated, {firstName}!"
            : $"Welcome to Coeurva, {firstName}!";
        var subMsg = isResend
            ? $"Our support team has updated your account details for <strong>{businessName}</strong>. Please review the information below and choose how to proceed."
            : $"Your account for <strong>{businessName}</strong> has been created by our support team. Please review the details below and choose how to proceed.";

        return $"""
        <div style="font-family:sans-serif;max-width:580px;margin:0 auto;padding:40px 24px;color:#374151">
          <div style="margin-bottom:28px">
            <span style="font-size:22px;font-weight:700;color:#14408C">Coeurva</span>
          </div>

          <h1 style="font-size:21px;font-weight:700;color:#1C2A4A;margin:0 0 8px">{headingMsg}</h1>
          <p style="color:#6b7280;margin:0 0 24px;line-height:1.6">{subMsg}</p>

          <!-- Account summary card -->
          <div style="background:#f9fafb;border:1px solid #e5e7eb;border-radius:10px;padding:20px;margin-bottom:24px">
            <p style="font-weight:700;color:#1C2A4A;margin:0 0 14px;font-size:13px;text-transform:uppercase;letter-spacing:0.05em">Your Account Details</p>
            <table style="width:100%;font-size:14px;border-collapse:collapse">
              <tr><td style="color:#6b7280;padding:4px 0;width:130px">Business</td><td style="color:#1C2A4A;font-weight:600">{businessName}</td></tr>
              <tr><td style="color:#6b7280;padding:4px 0">Email</td><td style="color:#1C2A4A">{email}</td></tr>
              {(phone is not null ? $"<tr><td style=\"color:#6b7280;padding:4px 0\">Phone</td><td style=\"color:#1C2A4A\">{phone}</td></tr>" : "")}
              <tr><td style="color:#6b7280;padding:4px 0">Plan</td>
                  <td><span style="display:inline-block;background:#dbeafe;color:#1e40af;padding:2px 10px;border-radius:12px;font-size:12px;font-weight:700">{planLabel}</span></td>
              </tr>
            </table>
          </div>

          <!-- Steps -->
          <div style="background:#f0f4ff;border-radius:10px;padding:20px;margin-bottom:24px">
            <p style="font-weight:700;color:#1C2A4A;margin:0 0 14px;font-size:13px;text-transform:uppercase;letter-spacing:0.05em">Getting Started</p>
            {Step(1, "Set your password", "Click \"Complete My Onboarding\" below to set a secure password. This link is valid for 7 days.")}
            {Step(2, "Log in to Coeurva", $"Once your password is set, log in at {appUrl} using your email address.")}
            {Step(3, "Complete your profile", "You'll be guided through a short setup to add any remaining business details.")}
          </div>

          <!-- Primary CTA -->
          {(setupLink is not null
            ? $"""<a href="{setupLink}" style="display:inline-block;background:#14408C;color:white;padding:13px 28px;border-radius:7px;text-decoration:none;font-weight:700;font-size:15px;margin-bottom:20px">Complete My Onboarding</a>"""
            : """<p style="color:#ef4444;font-size:13px;margin-bottom:20px">We couldn't generate your setup link. Please contact <a href="mailto:support@coeurva.com" style="color:#14408C">support@coeurva.com</a>.</p>"""
          )}

          <!-- Secondary actions -->
          <div style="border-top:1px solid #e5e7eb;padding-top:20px;margin-top:8px">
            <p style="font-size:13px;color:#6b7280;margin:0 0 12px">Not ready, or something doesn't look right?</p>
            <a href="{cancelLink}"
               style="display:inline-block;background:#f1f5f9;color:#475569;padding:9px 18px;border-radius:7px;text-decoration:none;font-size:13px;font-weight:600;margin-right:10px;margin-bottom:8px">
              Cancel Onboarding
            </a>
            <a href="{wrongInfoLink}"
               style="display:inline-block;background:#f1f5f9;color:#475569;padding:9px 18px;border-radius:7px;text-decoration:none;font-size:13px;font-weight:600;margin-bottom:8px">
              Wrong Information Entered
            </a>
          </div>

          <p style="color:#9ca3af;font-size:12px;border-top:1px solid #e5e7eb;padding-top:20px;margin-top:20px">
            This email was sent by the Coeurva support team. If you didn't expect this, contact us at
            <a href="mailto:support@coeurva.com" style="color:#14408C">support@coeurva.com</a>.
          </p>
        </div>
        """;
    }

    private static string Step(int n, string title, string desc) => $"""
        <div style="display:flex;gap:14px;margin-bottom:14px">
          <div style="flex-shrink:0;width:24px;height:24px;border-radius:50%;background:#14408C;color:white;
                      text-align:center;line-height:24px;font-size:12px;font-weight:700">{n}</div>
          <div>
            <strong style="color:#1C2A4A;font-size:14px">{title}</strong>
            <p style="color:#6b7280;font-size:13px;margin:2px 0 0">{desc}</p>
          </div>
        </div>
        """;

    private static string GenerateSlug(string businessName, Guid tenantId)
    {
        var base64 = Convert.ToBase64String(tenantId.ToByteArray())
            .Replace("/", "").Replace("+", "").Replace("=", "");
        var slug = businessName.ToLowerInvariant();
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\s-]", "");
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"\s+", "-");
        slug = slug.Trim('-');
        if (slug.Length > 60) slug = slug[..60].TrimEnd('-');
        return $"{slug}-{base64[..6]}";
    }

    [HttpGet("tenants")]
    public async Task<IActionResult> SearchTenants([FromQuery] string? q)
    {
        var isEmpty = string.IsNullOrWhiteSpace(q);
        Guid tenantIdParsed = Guid.Empty;
        var isUuid   = !isEmpty && Guid.TryParse(q, out tenantIdParsed);
        var tenantId = isUuid ? tenantIdParsed : Guid.Empty;

        using var conn = dapperContext.CreateConnection();

        var results = await conn.QueryAsync<TenantSearchResult>(
            """
            SELECT
                t.id                                    AS TenantId,
                t.name                                  AS BusinessName,
                u.email                                 AS OwnerEmail,
                s.plan_tier                             AS PlanTier,
                t.is_active                             AS IsActive,
                t.created_at                            AS CreatedAt,
                COUNT(DISTINCT tu.user_id)::int         AS UserCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            WHERE
                @IsEmpty
                OR (@IsUuid AND t.id = @TenantId)
                OR (NOT @IsUuid AND (
                    t.name ILIKE @Pattern
                    OR u.email ILIKE @Pattern
                ))
            GROUP BY t.id, t.name, t.is_active, t.created_at, u.email, s.plan_tier
            ORDER BY t.created_at DESC
            LIMIT 50
            """,
            new
            {
                IsEmpty  = isEmpty,
                IsUuid   = isUuid,
                TenantId = tenantId,
                Pattern  = $"%{q}%",
            });

        return Ok(results);
    }

    [HttpGet("tenants/{tenantId:guid}")]
    public async Task<IActionResult> GetTenantProfile(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();

        var profile = await conn.QuerySingleOrDefaultAsync<TenantProfileResult>(
            """
            SELECT
                t.id                                        AS TenantId,
                t.name                                      AS BusinessName,
                u.email                                     AS OwnerEmail,
                t.is_active                                 AS IsActive,
                t.suspension_reason                         AS SuspensionReason,
                t.suspended_at                              AS SuspendedAt,
                t.created_at                                AS CreatedAt,
                s.plan_tier                                 AS PlanTier,
                s.paymongo_subscription_id                  AS PayMongoSubscriptionId,
                s.status                                    AS SubscriptionStatus,
                s.next_billing_date                         AS NextBillingDate,
                s.next_billing_amount_php                   AS NextBillingAmountPhp,
                COUNT(DISTINCT tu.user_id)::int             AS UserCount,
                20                                          AS SeatLimit,
                COUNT(DISTINCT i.id)::int                   AS InvoiceCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN public.invoices i ON i.tenant_id = t.id AND i.is_deleted = false
            WHERE t.id = @TenantId
            GROUP BY t.id, t.name, t.is_active, t.suspension_reason, t.suspended_at,
                     t.created_at, u.email, s.plan_tier, s.paymongo_subscription_id,
                     s.status, s.next_billing_date, s.next_billing_amount_php
            """,
            new { TenantId = tenantId });

        if (profile is null)
            return NotFound(new { error = "Tenant not found." });

        var planHistory = await conn.QueryAsync<PlanHistoryEntry>(
            """
            SELECT plan_tier AS PlanTier, started_at AS StartedAt, ended_at AS EndedAt
            FROM public.tenant_plan_history
            WHERE tenant_id = @TenantId
            ORDER BY started_at DESC
            """,
            new { TenantId = tenantId });

        var recentBilling = await conn.QueryAsync<BillingTransactionEntry>(
            """
            SELECT
                id              AS TransactionId,
                amount_php      AS AmountPhp,
                status          AS Status,
                processed_at    AS ProcessedAt,
                paymongo_payment_id AS PayMongoPaymentId
            FROM public.tenant_billing_transactions
            WHERE tenant_id = @TenantId
            ORDER BY processed_at DESC
            LIMIT 12
            """,
            new { TenantId = tenantId });

        return Ok(new
        {
            profile,
            planHistory,
            recentBilling,
        });
    }

    [HttpGet("tenants/{tenantId:guid}/users")]
    public async Task<IActionResult> GetTenantUsers(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var users = await conn.QueryAsync<TenantUserEntry>(
            """
            SELECT
                tu.user_id              AS UserId,
                pu.full_name            AS FullName,
                pu.email                AS Email,
                tu.role                 AS Role,
                tu.is_active            AS IsActive,
                au.last_sign_in_at      AS LastLoginAt,
                tu.created_at           AS CreatedAt
            FROM public.tenant_users tu
            JOIN public.users pu ON pu.id = tu.user_id
            LEFT JOIN auth.users au ON au.id = tu.user_id
            WHERE tu.tenant_id = @TenantId
            ORDER BY tu.role DESC, tu.created_at ASC
            """,
            new { TenantId = tenantId });

        return Ok(users);
    }

    [HttpGet("tenants/{tenantId:guid}/activity")]
    public async Task<IActionResult> GetTenantActivity(
        Guid tenantId,
        [FromQuery] string? action = null,
        [FromQuery] string? entityType = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        if (pageSize > 200) pageSize = 200;
        var offset = (page - 1) * pageSize;

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var filterParams = new
        {
            TenantId = tenantId,
            Action = action,
            EntityType = entityType,
            FromDate = fromDate,
            ToDate = toDate,
            PageSize = pageSize,
            Offset = offset,
        };

        const string whereClause = """
            WHERE al.tenant_id = @TenantId
              AND (@Action     IS NULL OR al.action      = @Action)
              AND (@EntityType IS NULL OR al.entity_type = @EntityType)
              AND (@FromDate   IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate     IS NULL OR al.created_at <= @ToDate)
            """;

        var totalCount = await conn.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM public.audit_logs al {whereClause}",
            filterParams);

        var entries = await conn.QueryAsync<ActivityLogEntry>(
            $"""
            SELECT
                al.id               AS Id,
                al.sub_account_id   AS SubAccountId,
                al.user_id          AS UserId,
                al.action           AS Action,
                al.entity_type      AS EntityType,
                al.entity_id        AS EntityId,
                al.before_snapshot  AS BeforeSnapshot,
                al.after_snapshot   AS AfterSnapshot,
                al.ip_address       AS IpAddress,
                al.created_at       AS CreatedAt,
                pu.full_name        AS PerformerName,
                pu.email            AS PerformerEmail
            FROM public.audit_logs al
            LEFT JOIN public.users pu ON pu.id = al.user_id
            {whereClause}
            ORDER BY al.created_at DESC
            LIMIT @PageSize OFFSET @Offset
            """,
            filterParams);

        return Ok(new { totalCount, page, pageSize, entries });
    }

    [HttpGet("tenants/{tenantId:guid}/activity/export")]
    public async Task<IActionResult> ExportTenantActivity(
        Guid tenantId,
        [FromQuery] string? action = null,
        [FromQuery] string? entityType = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        const string whereClause = """
            WHERE al.tenant_id = @TenantId
              AND (@Action     IS NULL OR al.action      = @Action)
              AND (@EntityType IS NULL OR al.entity_type = @EntityType)
              AND (@FromDate   IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate     IS NULL OR al.created_at <= @ToDate)
            """;

        var entries = await conn.QueryAsync<ActivityLogEntry>(
            $"""
            SELECT
                al.id               AS Id,
                al.sub_account_id   AS SubAccountId,
                al.user_id          AS UserId,
                al.action           AS Action,
                al.entity_type      AS EntityType,
                al.entity_id        AS EntityId,
                al.before_snapshot  AS BeforeSnapshot,
                al.after_snapshot   AS AfterSnapshot,
                al.ip_address       AS IpAddress,
                al.created_at       AS CreatedAt,
                pu.full_name        AS PerformerName,
                pu.email            AS PerformerEmail
            FROM public.audit_logs al
            LEFT JOIN public.users pu ON pu.id = al.user_id
            {whereClause}
            ORDER BY al.created_at DESC
            """,
            new { TenantId = tenantId, Action = action, EntityType = entityType, FromDate = fromDate, ToDate = toDate });

        var sb = new StringBuilder();
        sb.AppendLine("Timestamp (UTC),Action,Entity Type,Entity ID,Performer Name,Performer Email,IP Address,Before Snapshot,After Snapshot");

        foreach (var e in entries)
        {
            sb.AppendLine(string.Join(',', [
                CsvEscape(e.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss")),
                CsvEscape(e.Action),
                CsvEscape(e.EntityType),
                CsvEscape(e.EntityId.ToString()),
                CsvEscape(e.PerformerName ?? ""),
                CsvEscape(e.PerformerEmail ?? ""),
                CsvEscape(e.IpAddress ?? ""),
                CsvEscape(e.BeforeSnapshot ?? ""),
                CsvEscape(e.AfterSnapshot ?? ""),
            ]));
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var filename = $"activity-{tenantId}-{DateTime.UtcNow:yyyyMMdd}.csv";
        return File(bytes, "text/csv", filename);
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return '"' + value.Replace("\"", "\"\"") + '"';
        return value;
    }

    // Note: user management actions (deactivation, role changes) are intentionally absent from
    // admin portal v1 — tenant owners manage their own users. Admin portal is investigative only.

    [HttpGet("tenants/{tenantId:guid}/payments")]
    public async Task<IActionResult> GetTenantPayments(
        Guid tenantId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (pageSize > 100) pageSize = 100;
        var offset = (page - 1) * pageSize;

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var total = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM public.tenant_billing_transactions WHERE tenant_id = @TenantId",
            new { TenantId = tenantId });

        var rows = await conn.QueryAsync<BillingTransactionEntry>(
            """
            SELECT
                id              AS TransactionId,
                amount_php      AS AmountPhp,
                status          AS Status,
                processed_at    AS ProcessedAt,
                paymongo_payment_id AS PayMongoPaymentId
            FROM public.tenant_billing_transactions
            WHERE tenant_id = @TenantId
            ORDER BY processed_at DESC
            LIMIT @PageSize OFFSET @Offset
            """,
            new { TenantId = tenantId, PageSize = pageSize, Offset = offset });

        return Ok(new
        {
            total,
            page,
            pageSize,
            items = rows,
        });
    }
}
