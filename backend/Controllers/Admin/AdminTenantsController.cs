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

public record AppErrorEntry(
    Guid Id,
    string ErrorType,
    string Source,
    string Message,
    string? StackTrace,
    int? HttpStatus,
    DateTime OccurredAt);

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
    string PlanTier = "starter");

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

public record OnboardingTicketDetail(
    Guid TicketId,
    Guid TenantId,
    string BusinessName,
    string? Phone,
    string OwnerEmail,
    string AssignedToEmail,
    string? Message,
    string? RequestedEmail,
    string Status,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    string PlanTier,
    string? FullName);

public record ResolveTicketRequest(
    string FirstName,
    string LastName,
    string? NewEmail,
    string? Phone,
    string BusinessName,
    string PlanTier);

public record PlanOverrideRequest(
    [property: JsonPropertyName("new_plan")] string NewPlan,
    [property: JsonPropertyName("expires_at")] DateTime? ExpiresAt,
    string Reason);

public record SuspendTenantRequest(string Reason);

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
[AdminActivity]
public class AdminTenantsController(
    DapperContext dapperContext,
    AppDbContext db,
    IConfiguration configuration,
    IEmailService emailService,
    HttpClient httpClient,
    IChainHashService chainHashService,
    ILogger<AdminTenantsController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions AuditJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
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

        var validPlans = new[] { "starter", "pro", "business", "enterprise" };
        var planTier   = (request.PlanTier?.ToLowerInvariant() is "free" ? "starter" : request.PlanTier?.ToLowerInvariant()) ?? "starter";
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

        var row = await conn.QuerySingleOrDefaultAsync<OnboardingTicketDetail>("""
            SELECT
                ot.id                   AS TicketId,
                ot.tenant_id            AS TenantId,
                t.name                  AS BusinessName,
                t.phone                 AS Phone,
                u.email                 AS OwnerEmail,
                ot.assigned_to_email    AS AssignedToEmail,
                ot.message              AS Message,
                ot.requested_email      AS RequestedEmail,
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

        var validPlans = new[] { "starter", "pro", "business", "enterprise" };
        var planTier   = (request.PlanTier?.ToLowerInvariant() is "free" ? "starter" : request.PlanTier?.ToLowerInvariant()) ?? "starter";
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

        // Update email in Supabase Auth if a new one was provided
        var newEmail = string.IsNullOrWhiteSpace(request.NewEmail) ? null : request.NewEmail.Trim().ToLowerInvariant();
        if (newEmail is not null)
        {
            var ownerId = await conn.ExecuteScalarAsync<Guid?>(
                "SELECT owner_id FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });

            if (ownerId is not null && ownerId != Guid.Empty)
            {
                try
                {
                    var emailPayload = JsonSerializer.Serialize(new { email = newEmail }, JsonOptions);
                    using var emailReq = new HttpRequestMessage(HttpMethod.Put, $"{supabaseUrl}/auth/v1/admin/users/{ownerId!.Value}");
                    emailReq.Content = new StringContent(emailPayload, Encoding.UTF8, "application/json");
                    emailReq.Headers.Add("apikey", serviceRoleKey);
                    emailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
                    var emailRes = await httpClient.SendAsync(emailReq, ct);
                    if (!emailRes.IsSuccessStatusCode)
                    {
                        var errBody = await emailRes.Content.ReadAsStringAsync(ct);
                        logger.LogWarning("Failed to update email for user {UserId}: {Body}", ownerId, errBody);
                        return BadRequest(new { error = "Could not update email in auth system. Please check the address and try again." });
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Exception updating email for user {UserId}", ownerId);
                    return BadRequest(new { error = "Could not update email in auth system." });
                }
            }
        }

        // Get owner email for the new welcome email (use updated address if changed)
        var ownerEmail = newEmail ?? await conn.ExecuteScalarAsync<string>(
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

    // ── Email templates (delegated to EmailTemplates.cs) ─────────────────────

    private static string PlanLabel(string tier) => EmailTemplates.PlanLabel(tier);

    internal static string BuildWelcomeEmail(
        string firstName, string businessName,
        string email, string? phone,
        string planTier, string? setupLink,
        string cancelLink, string wrongInfoLink, string appUrl,
        bool isResend = false)
        => EmailTemplates.BuildWelcomeEmail(
            firstName, businessName, email, phone, planTier,
            setupLink, cancelLink, wrongInfoLink, appUrl, isResend);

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
    public async Task<IActionResult> SearchTenants([FromQuery] string? q, [FromQuery] string? plan)
    {
        if (string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(plan))
            return BadRequest(new { error = "Query parameter 'q' or 'plan' is required." });

        var hasQuery = !string.IsNullOrWhiteSpace(q);
        var tenantIdParsed = Guid.Empty;
        var isUuid   = hasQuery && Guid.TryParse(q, out tenantIdParsed);
        var tenantId = isUuid ? tenantIdParsed : Guid.Empty;
        var hasPlan  = !string.IsNullOrWhiteSpace(plan);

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
                (NOT @HasQuery OR (
                    (@IsUuid AND t.id = @TenantId)
                    OR (NOT @IsUuid AND (
                        t.name ILIKE @Pattern
                        OR u.email ILIKE @Pattern
                    ))
                ))
                AND (NOT @HasPlan OR LOWER(s.plan_tier) = LOWER(@Plan))
            GROUP BY t.id, t.name, t.is_active, t.created_at, u.email, s.plan_tier
            ORDER BY t.created_at DESC
            LIMIT 50
            """,
            new
            {
                IsUuid   = isUuid,
                TenantId = tenantId,
                Pattern  = $"%{q}%",
                HasQuery = hasQuery,
                HasPlan  = hasPlan,
                Plan     = plan,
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
              AND (@Action::varchar     IS NULL OR al.action      = @Action)
              AND (@EntityType::varchar IS NULL OR al.entity_type = @EntityType)
              AND (@FromDate::timestamptz IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate::timestamptz   IS NULL OR al.created_at <= @ToDate)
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

    [HttpGet("tenants/{tenantId:guid}/errors")]
    public async Task<IActionResult> GetTenantErrors(Guid tenantId, [FromQuery] int days = 30)
    {
        if (days > 365) days = 365;

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var since = DateTime.UtcNow.AddDays(-days);

        var entries = await conn.QueryAsync<AppErrorEntry>(
            """
            SELECT
                id           AS Id,
                error_type   AS ErrorType,
                source       AS Source,
                message      AS Message,
                stack_trace  AS StackTrace,
                http_status  AS HttpStatus,
                occurred_at  AS OccurredAt
            FROM public.app_errors
            WHERE tenant_id = @TenantId AND occurred_at >= @Since
            ORDER BY occurred_at DESC
            """,
            new { TenantId = tenantId, Since = since });

        var list = entries.ToList();

        return Ok(new { count = list.Count, errors = list });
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
              AND (@Action::varchar     IS NULL OR al.action      = @Action)
              AND (@EntityType::varchar IS NULL OR al.entity_type = @EntityType)
              AND (@FromDate::timestamptz IS NULL OR al.created_at >= @FromDate)
              AND (@ToDate::timestamptz   IS NULL OR al.created_at <= @ToDate)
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

    [HttpGet("tenants/{tenantId:guid}/verify-chain")]
    public async Task<IActionResult> VerifyChain(
        Guid tenantId,
        [FromQuery] string entity = "Invoice",
        CancellationToken ct = default)
    {
        ChainVerificationResult result;
        try
        {
            result = await chainHashService.VerifyChainAsync(tenantId, entity, ct);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        var verified = result.Records.Count(r => r.Status == ChainRecordStatus.Valid);

        return Ok(new
        {
            entity,
            total = result.TotalRecords,
            verified,
            broken = result.TotalRecords - verified,
            firstBrokenAt = result.FirstBrokenAt,
            brokenReason = result.BrokenReason,
            results = result.Records.Select(r => new
            {
                recordId = r.Id,
                sequenceNumber = r.SequenceNumber,
                sequencePosition = r.SequencePosition,
                status = r.Status switch
                {
                    ChainRecordStatus.Valid   => "ok",
                    ChainRecordStatus.Broken  => "broken",
                    _                         => "downstream_broken",
                },
                storedHash = r.StoredHash,
            }),
        });
    }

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

    // ── Manual subscription management ────────────────────────────────────────

    private static readonly string[] ValidPlanOverrideTiers = ["Starter", "Pro", "Business", "Enterprise"];

    [HttpPost("tenants/{tenantId:guid}/plan-override")]
    public async Task<IActionResult> OverridePlan(
        Guid tenantId,
        [FromBody] PlanOverrideRequest request,
        CancellationToken ct)
    {
        if (!ValidPlanOverrideTiers.Contains(request.NewPlan, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "new_plan must be one of Starter, Pro, Business, Enterprise." });
        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "Reason is required." });

        using var conn = dapperContext.CreateConnection();

        var oldPlan = await conn.ExecuteScalarAsync<string?>(
            "SELECT plan_tier FROM public.tenant_subscriptions WHERE tenant_id = @TenantId",
            new { TenantId = tenantId });

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });
        if (!exists) return NotFound(new { error = "Tenant not found." });

        var now = DateTime.UtcNow;

        await conn.ExecuteAsync("""
            UPDATE public.tenants
            SET plan_override_tier = @NewPlan, plan_override_expires_at = @ExpiresAt, updated_at = @Now
            WHERE id = @TenantId
            """,
            new { TenantId = tenantId, NewPlan = request.NewPlan, request.ExpiresAt, Now = now });

        await conn.ExecuteAsync("""
            UPDATE public.tenant_subscriptions
            SET plan_tier = @NewPlan, updated_at = @Now
            WHERE tenant_id = @TenantId
            """,
            new { TenantId = tenantId, NewPlan = request.NewPlan, Now = now });

        await WriteAuditLogAsync(conn, tenantId, "PLAN_OVERRIDE", "TenantPlan", tenantId,
            beforeSnapshot: new { planTier = oldPlan },
            afterSnapshot: new { planTier = request.NewPlan, expiresAt = request.ExpiresAt, reason = request.Reason },
            ct);

        logger.LogInformation("Admin overrode plan for tenant {TenantId} to {NewPlan}", tenantId, request.NewPlan);

        return Ok(new { message = "Plan override applied." });
    }

    [HttpPost("tenants/{tenantId:guid}/suspend")]
    public async Task<IActionResult> SuspendTenant(
        Guid tenantId,
        [FromBody] SuspendTenantRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "Reason is required." });

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });
        if (!exists) return NotFound(new { error = "Tenant not found." });

        var now = DateTime.UtcNow;

        await conn.ExecuteAsync("""
            UPDATE public.tenants
            SET is_active = FALSE, suspension_reason = @Reason, suspended_at = @Now, updated_at = @Now
            WHERE id = @TenantId
            """,
            new { TenantId = tenantId, request.Reason, Now = now });

        await WriteAuditLogAsync(conn, tenantId, "SUSPEND", "Tenant", tenantId,
            beforeSnapshot: new { isActive = true },
            afterSnapshot: new { isActive = false, suspensionReason = request.Reason },
            ct);

        logger.LogInformation("Admin suspended tenant {TenantId}", tenantId);

        return Ok(new { message = "Tenant suspended." });
    }

    [HttpPost("tenants/{tenantId:guid}/reinstate")]
    public async Task<IActionResult> ReinstateTenant(Guid tenantId, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });
        if (!exists) return NotFound(new { error = "Tenant not found." });

        var now = DateTime.UtcNow;

        await conn.ExecuteAsync("""
            UPDATE public.tenants
            SET is_active = TRUE, suspension_reason = NULL, suspended_at = NULL, updated_at = @Now
            WHERE id = @TenantId
            """,
            new { TenantId = tenantId, Now = now });

        await WriteAuditLogAsync(conn, tenantId, "REINSTATE", "Tenant", tenantId,
            beforeSnapshot: new { isActive = false },
            afterSnapshot: new { isActive = true },
            ct);

        logger.LogInformation("Admin reinstated tenant {TenantId}", tenantId);

        return Ok(new { message = "Tenant reinstated." });
    }

    private async Task WriteAuditLogAsync(
        System.Data.IDbConnection conn,
        Guid tenantId,
        string action,
        string entityType,
        Guid entityId,
        object? beforeSnapshot,
        object? afterSnapshot,
        CancellationToken ct)
    {
        var adminUserIdRaw = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        Guid? adminUserId = Guid.TryParse(adminUserIdRaw, out var uid) ? uid : null;

        await conn.ExecuteAsync("""
            INSERT INTO audit_logs
                (id, tenant_id, sub_account_id, user_id, action, entity_type, entity_id,
                 before_snapshot, after_snapshot, ip_address, created_at)
            VALUES
                (@Id, @TenantId, NULL, @UserId, @Action, @EntityType, @EntityId,
                 @BeforeSnapshot::jsonb, @AfterSnapshot::jsonb, @IpAddress, @Now)
            """,
            new
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                UserId = adminUserId,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                BeforeSnapshot = beforeSnapshot is null ? null : JsonSerializer.Serialize(beforeSnapshot, AuditJsonOptions),
                AfterSnapshot = afterSnapshot is null ? null : JsonSerializer.Serialize(afterSnapshot, AuditJsonOptions),
                IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Now = DateTime.UtcNow,
            });
    }
}
