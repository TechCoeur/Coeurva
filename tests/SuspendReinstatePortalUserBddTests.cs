using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
/// Feature: Suspend and Reinstate Portal User
///
///   Scenario 1 — Admin suspends an agent
///     Given a portal admin provides a reason and clicks "Suspend"
///     When POST /api/admin/portal-users/{id}/suspend is called
///     Then admin_users.is_active is set to false with suspension_reason and suspended_at
///     And the agent's Supabase Auth session is invalidated
///     And an audit log entry is written with action='PORTAL_USER_SUSPENDED'
///
///   Scenario 2 — Admin reinstates a suspended agent
///     Given a portal admin clicks "Reinstate" for a suspended agent
///     When POST /api/admin/portal-users/{id}/reinstate is called
///     Then admin_users.is_active is set to true and suspension fields are cleared
///     And an audit log entry is written with action='PORTAL_USER_REINSTATED'
///
///   Scenario 3 — Self-suspension is blocked
///     Given the calling admin targets their own user id
///     When POST /api/admin/portal-users/{id}/suspend is called
///     Then the request returns 400 Bad Request and no row is changed
///
///   Scenario 4 — Only portal admins can suspend
///     Given the signed-in agent has portal_role='support_agent'
///     When they attempt POST /api/admin/portal-users/{id}/suspend
///     Then the request returns 403 Forbidden
///
///   Scenario 5 — Suspended admin is blocked from further admin requests
///     Given an agent's admin_users.is_active has been set to false
///     When they call any /api/admin/* endpoint with a still-valid JWT
///     Then the request returns 403 Forbidden with "Portal access suspended"
/// </summary>
public class SuspendReinstatePortalUserBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SuspendReinstatePortalUserBddTests(WebApplicationFactory<Program> factory)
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
    // Scenario 1 — Admin suspends an agent
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_ValidSuspend_SetsInactiveAndWritesAuditLog()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var targetId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, targetId, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent", "support_agent");

        try
        {
            var client = BuildPortalClient(callerId);
            var response = await client.PostAsJsonAsync($"/api/admin/portal-users/{targetId}/suspend", new
            {
                reason = "Left the team",
            });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await conn.QuerySingleAsync<(bool IsActive, string? SuspensionReason, DateTime? SuspendedAt)>(
                "SELECT is_active AS IsActive, suspension_reason AS SuspensionReason, suspended_at AS SuspendedAt FROM public.admin_users WHERE id = @id",
                new { id = targetId });

            Assert.False(row.IsActive);
            Assert.Equal("Left the team", row.SuspensionReason);
            Assert.NotNull(row.SuspendedAt);

            var auditCount = await conn.QuerySingleAsync<int>(
                "SELECT count(*) FROM public.audit_logs WHERE entity_id = @id AND entity_type = 'PortalUser' AND action = 'PORTAL_USER_SUSPENDED'",
                new { id = targetId });

            Assert.Equal(1, auditCount);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, callerId, targetId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Admin reinstates a suspended agent
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_ValidReinstate_SetsActiveAndWritesAuditLog()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var targetId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, targetId, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent", "support_agent", isActive: false);
        await conn.ExecuteAsync(
            "UPDATE public.admin_users SET suspension_reason = 'Previously suspended', suspended_at = now() WHERE id = @id",
            new { id = targetId });

        try
        {
            var client = BuildPortalClient(callerId);
            var response = await client.PostAsync($"/api/admin/portal-users/{targetId}/reinstate", null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await conn.QuerySingleAsync<(bool IsActive, string? SuspensionReason, DateTime? SuspendedAt)>(
                "SELECT is_active AS IsActive, suspension_reason AS SuspensionReason, suspended_at AS SuspendedAt FROM public.admin_users WHERE id = @id",
                new { id = targetId });

            Assert.True(row.IsActive);
            Assert.Null(row.SuspensionReason);
            Assert.Null(row.SuspendedAt);

            var auditCount = await conn.QuerySingleAsync<int>(
                "SELECT count(*) FROM public.audit_logs WHERE entity_id = @id AND entity_type = 'PortalUser' AND action = 'PORTAL_USER_REINSTATED'",
                new { id = targetId });

            Assert.Equal(1, auditCount);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, callerId, targetId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Self-suspension is blocked
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_SelfSuspend_Returns400AndLeavesRowUnchanged()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        try
        {
            var client = BuildPortalClient(callerId);
            var response = await client.PostAsJsonAsync($"/api/admin/portal-users/{callerId}/suspend", new
            {
                reason = "Trying to suspend myself",
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var row = await conn.QuerySingleAsync<bool>(
                "SELECT is_active FROM public.admin_users WHERE id = @id",
                new { id = callerId });

            Assert.True(row);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, callerId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 4 — Only portal admins can suspend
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

        var targetId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, targetId, $"boon.quitoriano+qa-target-{suffix}@gmail.com", "QA Target Agent", "support_agent");

        try
        {
            var client = BuildPortalClient(agentId);
            var response = await client.PostAsJsonAsync($"/api/admin/portal-users/{targetId}/suspend", new
            {
                reason = "Should not be allowed",
            });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            var row = await conn.QuerySingleAsync<bool>(
                "SELECT is_active FROM public.admin_users WHERE id = @id",
                new { id = targetId });

            Assert.True(row);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, agentId, targetId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 5 — Suspended admin is blocked from further admin requests
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario5_SuspendedCaller_Returns403OnSubsequentRequest()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var suspendedId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-suspended-{suffix}@gmail.com", "QA Suspended Agent");
        await SeedAdminUserAsync(conn, suspendedId, $"boon.quitoriano+qa-suspended-{suffix}@gmail.com", "QA Suspended Agent", "support_agent", isActive: false);

        try
        {
            var client = BuildPortalClient(suspendedId);
            var response = await client.GetAsync("/api/admin/portal-users");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Portal access suspended", body);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, suspendedId);
        }
    }
}
