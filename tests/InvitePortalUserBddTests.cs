using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Invite Portal User
///
///   Scenario 1 — Inviting a new support agent
///     Given the portal admin clicks "Invite Agent"
///     When they enter a name, email address, and select a role (Support Agent | Admin)
///     And click "Send Invite"
///     Then Supabase Auth sends an invite email to the specified address
///     And a pending admin_users row is created with is_active=false
///     And an audit log entry is written with action='PORTAL_USER_INVITED'
///     And the new agent appears in the list with a "Pending" status badge
///
///   Scenario 2 — Invited agent completes setup
///     Given the agent receives the invite email and clicks the setup link
///     When they set their password on the Supabase Auth invite flow
///     Then their admin_users row is updated to is_active=true
///     And the techcoeur_admin: true custom claim is applied to their JWT
///     And they can sign in at /admin/login immediately
///
///     NOTE: this scenario is verified by the on_portal_user_login trigger/function
///     (see AddPortalUserLoginActivationTrigger migration) and was confirmed manually
///     against the Supabase database. It is intentionally not exercised here because
///     doing so would require driving auth.users.last_sign_in_at outside of Supabase's
///     own GoTrue sign-in path, which risks violating invariants on shared auth infra.
///
///   Scenario 3 — Inviting a duplicate email is blocked
///     Given boon.quitoriano@gmail.com already exists as an admin_users record
///     When a portal admin tries to invite boon.quitoriano@gmail.com again
///     Then the form shows "This email already has portal access"
///     And no invite is sent
///
///   Scenario 4 — Only portal admins can send invites
///     Given the signed-in agent has portal_role='support_agent'
///     When they attempt POST /api/admin/portal-users
///     Then the request returns 403 Forbidden
/// </summary>
public class InvitePortalUserBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public InvitePortalUserBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string? ConnectionString =>
        Environment.GetEnvironmentVariable("DATABASE_URL");

    private static string? SupabaseUrl =>
        Environment.GetEnvironmentVariable("SUPABASE_URL");

    private static string? SupabaseServiceRoleKey =>
        Environment.GetEnvironmentVariable("SUPABASE_SERVICE_ROLE_KEY");

    private static bool HasSupabaseCredentials() =>
        !string.IsNullOrWhiteSpace(ConnectionString)
        && !string.IsNullOrWhiteSpace(SupabaseUrl)
        && !string.IsNullOrWhiteSpace(SupabaseServiceRoleKey);

    private HttpClient BuildPortalClient(Guid callerId)
    {
        var client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddAuthentication("PortalTest")
                        .AddScheme<AuthenticationSchemeOptions, PortalTestAuthHandler>("PortalTest", _ => { });

                    services.PostConfigure<AuthorizationOptions>(opts =>
                    {
                        opts.DefaultPolicy = new AuthorizationPolicyBuilder("PortalTest")
                            .RequireAuthenticatedUser()
                            .Build();
                        opts.AddPolicy(Policies.AdminOnly,
                            p => p.AddAuthenticationSchemes("PortalTest")
                                  .AddRequirements(new AdminRequirement()));
                    });

                    services.AddSingleton<IAuthorizationHandler, AdminRequirementHandler>();
                });
            })
            .CreateClient();

        client.DefaultRequestHeaders.Add("X-Test-User-Id", callerId.ToString());
        return client;
    }

    /// <summary>
    /// Creates a real, pre-confirmed Supabase auth user (no email sent) so a fixture
    /// admin_users row can satisfy the FK to auth.users(id).
    /// </summary>
    private static async Task<Guid> CreateAuthUserAsync(HttpClient http, string email, string fullName)
    {
        var payload = new
        {
            email,
            password = $"Test-{Guid.NewGuid():N}!1",
            email_confirm = true,
            user_metadata = new { full_name = fullName },
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}/auth/v1/admin/users");
        req.Headers.Add("apikey", SupabaseServiceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseServiceRoleKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var res = await http.SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Failed to create fixture auth user: {res.StatusCode} {body}");

        using var doc = JsonDocument.Parse(body);
        return Guid.Parse(doc.RootElement.GetProperty("id").GetString()!);
    }

    private static async Task DeleteAuthUserAsync(HttpClient http, Guid id)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"{SupabaseUrl}/auth/v1/admin/users/{id}");
        req.Headers.Add("apikey", SupabaseServiceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseServiceRoleKey);
        await http.SendAsync(req);
    }

    private static async Task SeedAdminUserAsync(
        NpgsqlConnection conn, Guid id, string email, string fullName, string portalRole, bool isActive = true)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO public.admin_users (id, full_name, email, portal_role, is_active, created_at)
            VALUES (@id, @fullName, @email, @portalRole, @isActive, now())
            """,
            new { id, fullName, email, portalRole, isActive });
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, HttpClient supabaseHttp, params Guid[] authUserIds)
    {
        // Deleting the auth.users row cascades to admin_users (ON DELETE CASCADE).
        foreach (var id in authUserIds)
        {
            await conn.ExecuteAsync("DELETE FROM public.audit_logs WHERE entity_id = @id", new { id });
            await DeleteAuthUserAsync(supabaseHttp, id);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Inviting a new support agent
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_ValidInvite_CreatesPendingAdminUserAndAuditLog()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        // Uses a real, deliverable inbox (with a unique plus-address per run) since this
        // scenario triggers an actual Supabase invite email — a fake address would bounce.
        var inviteEmail = $"boon.quitoriano+qa-invite-{suffix}@gmail.com";
        Guid? newUserId = null;

        try
        {
            var client = BuildPortalClient(callerId);
            var response = await client.PostAsJsonAsync("/api/admin/portal-users", new
            {
                fullName = "QA New Agent",
                email = inviteEmail,
                portalRole = "support_agent",
            });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            newUserId = Guid.Parse(json.RootElement.GetProperty("id").GetString()!);

            var row = await conn.QuerySingleAsync<(bool IsActive, string PortalRole, string Email)>(
                "SELECT is_active AS IsActive, portal_role AS PortalRole, email AS Email FROM public.admin_users WHERE id = @id",
                new { id = newUserId });

            Assert.False(row.IsActive, "Invited users must start pending (is_active=false)");
            Assert.Equal("support_agent", row.PortalRole);
            Assert.Equal(inviteEmail, row.Email);

            var auditCount = await conn.QuerySingleAsync<int>(
                "SELECT count(*) FROM public.audit_logs WHERE entity_id = @id AND entity_type = 'PortalUser' AND action = 'PORTAL_USER_INVITED'",
                new { id = newUserId });

            Assert.Equal(1, auditCount);
        }
        finally
        {
            var idsToClean = newUserId.HasValue ? new[] { callerId, newUserId.Value } : new[] { callerId };
            await CleanupAsync(conn, supabaseHttp, idsToClean);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Inviting a duplicate email is blocked
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_DuplicateEmail_Returns409AndSendsNoInvite()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var existingId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-existing-{suffix}@gmail.com", "QA Existing Agent");
        var existingEmail = $"boon.quitoriano+qa-existing-{suffix}@gmail.com";
        await SeedAdminUserAsync(conn, existingId, existingEmail, "QA Existing Agent", "support_agent");

        try
        {
            var client = BuildPortalClient(callerId);
            var response = await client.PostAsJsonAsync("/api/admin/portal-users", new
            {
                fullName = "Duplicate Attempt",
                email = existingEmail,
                portalRole = "support_agent",
            });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("This email already has portal access", body);

            var count = await conn.QuerySingleAsync<int>(
                "SELECT count(*) FROM public.admin_users WHERE lower(email) = lower(@email)",
                new { email = existingEmail });

            Assert.Equal(1, count); // still exactly one row — no duplicate was inserted
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, callerId, existingId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 4 — Only portal admins can send invites
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_SupportAgentCaller_Returns403()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var agentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Support Agent");
        await SeedAdminUserAsync(conn, agentId, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Support Agent", "support_agent");

        try
        {
            var client = BuildPortalClient(agentId);
            var response = await client.PostAsJsonAsync("/api/admin/portal-users", new
            {
                fullName = "Should Not Be Invited",
                email = $"boon.quitoriano+qa-blocked-{suffix}@gmail.com",
                portalRole = "support_agent",
            });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            var count = await conn.QuerySingleAsync<int>(
                "SELECT count(*) FROM public.admin_users WHERE email = @email",
                new { email = $"boon.quitoriano+qa-blocked-{suffix}@gmail.com" });

            Assert.Equal(0, count);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, agentId);
        }
    }
}

/// <summary>
/// Test authentication handler for portal-user invite tests. Reads the caller's
/// user id from the X-Test-User-Id header (set per-test via BuildPortalClient) so
/// each scenario can authenticate as a specific seeded admin_users row.
/// </summary>
public class PortalTestAuthHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var callerId = Request.Headers["X-Test-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(callerId))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, callerId),
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
        };
        var identity = new ClaimsIdentity(claims, "PortalTest");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "PortalTest");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
