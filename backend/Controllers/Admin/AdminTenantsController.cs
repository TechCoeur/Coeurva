using System.Net.Http.Headers;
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
    string BusinessName);

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminTenantsController(
    DapperContext dapperContext,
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
        if (string.IsNullOrWhiteSpace(request.FirstName)) return BadRequest(new { error = "First name is required." });
        if (string.IsNullOrWhiteSpace(request.LastName))  return BadRequest(new { error = "Last name is required." });
        if (string.IsNullOrWhiteSpace(request.Email))     return BadRequest(new { error = "Email is required." });
        if (string.IsNullOrWhiteSpace(request.BusinessName)) return BadRequest(new { error = "Business name is required." });

        var supabaseUrl    = configuration["SUPABASE_URL"]             ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var serviceRoleKey = configuration["SUPABASE_SERVICE_ROLE_KEY"] ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");
        var appUrl         = configuration["APP_URL"] ?? "https://app.coeurva.com";

        var fullName = $"{request.FirstName.Trim()} {request.LastName.Trim()}";
        var email    = request.Email.Trim().ToLowerInvariant();

        // 1. Create Supabase auth user (admin API, email already confirmed)
        Guid ownerId;
        try
        {
            var createPayload = new
            {
                email         = email,
                email_confirm = true,
                user_metadata = new { full_name = fullName }
            };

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
                var msg = err.TryGetProperty("msg", out var m)     ? m.GetString()
                        : err.TryGetProperty("message", out var m2) ? m2.GetString()
                        : "Failed to create user account.";
                var status = (int)res.StatusCode;
                if (status == 422 && msg?.Contains("already registered", StringComparison.OrdinalIgnoreCase) == true)
                    return Conflict(new { error = "A user with this email address already exists." });
                return StatusCode(status, new { error = msg });
            }

            var userEl = JsonSerializer.Deserialize<JsonElement>(body);
            ownerId = Guid.Parse(userEl.GetProperty("id").GetString()!);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            logger.LogError(ex, "Failed to create Supabase user during admin onboarding for {Email}", email);
            return StatusCode(502, new { error = "Failed to create user account. Please try again." });
        }

        // 2. Generate a password-recovery link so the tenant can set their own password
        string? setupLink = null;
        try
        {
            var linkPayload = new
            {
                type        = "recovery",
                email       = email,
                redirect_to = $"{appUrl}/onboarding"
            };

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
            logger.LogWarning(ex, "Could not generate setup link for {Email} — will omit from email", email);
        }

        // 3. Insert tenant + public user + tenant_user + user_role
        var tenantId = Guid.NewGuid();
        var slug     = GenerateSlug(request.BusinessName, tenantId);
        var now      = DateTime.UtcNow;

        using var conn = dapperContext.CreateConnection();

        await conn.ExecuteAsync("""
            INSERT INTO public.tenants (id, name, slug, owner_id, phone, default_currency, is_active, onboarding_completed, created_at, updated_at)
            VALUES (@Id, @Name, @Slug, @OwnerId, @Phone, 'PHP', TRUE, FALSE, @Now, @Now)
            """,
            new { Id = tenantId, Name = request.BusinessName, Slug = slug, OwnerId = ownerId, Phone = request.Phone, Now = now });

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

        logger.LogInformation(
            "Admin onboarded tenant {TenantId} for {Email} (owner {OwnerId})",
            tenantId, email, ownerId);

        // 4. Send welcome email
        try
        {
            await emailService.SendAsync(new EmailMessage(
                To:       email,
                Subject:  $"Welcome to Coeurva, {request.FirstName}!",
                HtmlBody: BuildWelcomeEmail(request.FirstName, request.BusinessName, setupLink, appUrl)
            ), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Tenant {TenantId} created but welcome email failed for {Email}", tenantId, email);
        }

        return Ok(new { tenantId, message = "Tenant onboarded and welcome email sent." });
    }

    private static string BuildWelcomeEmail(string firstName, string businessName, string? setupLink, string appUrl) => $"""
        <div style="font-family:sans-serif;max-width:560px;margin:0 auto;padding:40px 24px;color:#374151">
          <div style="margin-bottom:32px">
            <span style="font-size:22px;font-weight:700;color:#14408C;font-family:sans-serif">Coeurva</span>
          </div>

          <h1 style="font-size:22px;font-weight:700;color:#1C2A4A;margin:0 0 8px">Welcome to Coeurva, {firstName}!</h1>
          <p style="color:#6b7280;margin:0 0 28px">
            Your account for <strong>{businessName}</strong> has been created by our support team.
            Follow the steps below to get started.
          </p>

          <div style="background:#f9fafb;border-radius:10px;padding:24px;margin-bottom:28px">
            <div style="display:flex;gap:16px;margin-bottom:20px">
              <div style="flex-shrink:0;width:28px;height:28px;border-radius:50%;background:#14408C;color:white;
                          display:flex;align-items:center;justify-content:center;font-size:13px;font-weight:700;line-height:28px;text-align:center">1</div>
              <div>
                <p style="font-weight:600;color:#1C2A4A;margin:4px 0 4px"><strong>Set your password</strong></p>
                <p style="color:#6b7280;font-size:14px;margin:0">
                  Click the button below to set a secure password for your account. This link is valid for 24 hours.
                </p>
              </div>
            </div>
            <div style="display:flex;gap:16px;margin-bottom:20px">
              <div style="flex-shrink:0;width:28px;height:28px;border-radius:50%;background:#14408C;color:white;
                          display:flex;align-items:center;justify-content:center;font-size:13px;font-weight:700;line-height:28px;text-align:center">2</div>
              <div>
                <p style="font-weight:600;color:#1C2A4A;margin:4px 0 4px"><strong>Log in to your account</strong></p>
                <p style="color:#6b7280;font-size:14px;margin:0">
                  Once your password is set, log in at <a href="{appUrl}" style="color:#14408C">{appUrl}</a> using your email address.
                </p>
              </div>
            </div>
            <div style="display:flex;gap:16px">
              <div style="flex-shrink:0;width:28px;height:28px;border-radius:50%;background:#14408C;color:white;
                          display:flex;align-items:center;justify-content:center;font-size:13px;font-weight:700;line-height:28px;text-align:center">3</div>
              <div>
                <p style="font-weight:600;color:#1C2A4A;margin:4px 0 4px"><strong>Complete your business profile</strong></p>
                <p style="color:#6b7280;font-size:14px;margin:0">
                  After logging in, you'll be guided through a quick onboarding to add your business details, preferences, and any remaining information.
                </p>
              </div>
            </div>
          </div>

          {(setupLink is not null ? $"""
          <a href="{setupLink}"
             style="display:inline-block;background:#14408C;color:white;padding:13px 28px;
                    border-radius:7px;text-decoration:none;font-weight:600;font-size:15px;margin-bottom:28px">
            Set my password
          </a>
          """ : $"""
          <p style="color:#ef4444;font-size:13px;margin-bottom:28px">
            We couldn't generate your setup link automatically. Please contact our support team at
            <a href="mailto:support@coeurva.com" style="color:#14408C">support@coeurva.com</a> and we'll send it to you right away.
          </p>
          """)}

          <p style="color:#9ca3af;font-size:12px;border-top:1px solid #e5e7eb;padding-top:20px;margin:0">
            This email was sent by the Coeurva support team on behalf of your account setup.
            If you did not expect this, please contact us at
            <a href="mailto:support@coeurva.com" style="color:#14408C">support@coeurva.com</a>.
          </p>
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
