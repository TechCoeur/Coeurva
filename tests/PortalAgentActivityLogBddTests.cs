using System.Net;
using System.Net.Http.Headers;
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
/// Feature: Portal Agent Activity Log
///
///   Scenario 1 — Viewing all actions taken by a specific agent
///     Given the portal admin clicks on an agent's name in the portal user list
///     When the agent detail page loads
///     Then all audit_log entries where performed_by = agent's user_id are listed
///     And each entry shows: timestamp (PHT), action, entity type, entity ID, and affected tenant
///
///   Scenario 2 — Filtering by action type
///     Given the agent activity log is displayed
///     When the admin filters by "PLAN_OVERRIDE"
///     Then only plan override actions by that agent are shown
///
///   Scenario 3 — Sensitive actions are visually highlighted
///     Given the agent has performed PLAN_OVERRIDE, PORTAL_USER_SUSPENDED, or TENANT_SUSPENDED actions
///     When those rows appear in the log
///     Then they are shown with an amber left border to indicate privileged actions
///
///   Scenario 4 — Exporting the agent activity log
///     Given the activity log is displayed
///     When the admin clicks "Export CSV"
///     Then a CSV of all entries for that agent is downloaded
/// </summary>
public class PortalAgentActivityLogBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public PortalAgentActivityLogBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SQL invariant unit tests — no database required
    // ═══════════════════════════════════════════════════════════════════════════

    private static string ControllerSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "backend", "Controllers", "Admin", "AdminPortalUsersController.cs"));
        return File.ReadAllText(path);
    }

    [Fact]
    public void Scenario1_ActivityQuery_ScopedToUserId()
    {
        var src = ControllerSource();
        Assert.Contains("al.user_id = @UserId", src);
    }

    [Fact]
    public void Scenario1_ActivityQuery_OrderedNewestFirst()
    {
        var src = ControllerSource();
        Assert.Contains("ORDER BY al.created_at DESC", src);
    }

    [Fact]
    public void Scenario1_ActivityQuery_JoinsTenantsForContext()
    {
        var src = ControllerSource();
        Assert.Contains("LEFT JOIN public.tenants t ON t.id = al.tenant_id", src);
        Assert.Contains("TenantName", src);
    }

    [Fact]
    public void Scenario1_ActivityResponse_IncludesAllRequiredFields()
    {
        var src = ControllerSource();
        Assert.Contains("AS PerformedAt", src);
        Assert.Contains("AS Action", src);
        Assert.Contains("AS EntityType", src);
        Assert.Contains("AS EntityId", src);
        Assert.Contains("AS TenantId", src);
        Assert.Contains("AS TenantName", src);
    }

    [Fact]
    public void Scenario2_ActionFilter_IsNullableGuarded()
    {
        var src = ControllerSource();
        Assert.Contains("IS NULL OR al.action", src);
    }

    [Fact]
    public void Scenario4_CsvExport_ContainsCsvHeaderRow()
    {
        var src = ControllerSource();
        Assert.Contains("Timestamp (UTC),Action,Entity Type,Entity ID,Tenant,Old Value,New Value", src);
    }

    [Fact]
    public void Scenario4_CsvExport_UsesSameFilters()
    {
        var src = ControllerSource();
        Assert.Contains("GetActivity", src);
        Assert.Contains("ExportActivity", src);
        Assert.Contains("IS NULL OR al.action", src);
        Assert.Contains("IS NULL OR al.created_at >= @FromDate", src);
        Assert.Contains("IS NULL OR al.created_at <= @ToDate", src);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Route and authorisation unit tests — no database required
    // ═══════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ActivityEndpoint_WithoutAuth_Returns401()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = _factory.CreateClient();
        var response = await client.GetAsync($"/api/admin/portal-users/{Guid.NewGuid()}/activity");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ExportEndpoint_WithoutAuth_Returns401()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = _factory.CreateClient();
        var response = await client.GetAsync($"/api/admin/portal-users/{Guid.NewGuid()}/activity/export");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Integration tests — require SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL
    // ═══════════════════════════════════════════════════════════════════════════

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

    private static bool HasDatabaseUrl() =>
        !string.IsNullOrWhiteSpace(ConnectionString);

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

    private static async Task<Guid> SeedTenantAsync(NpgsqlConnection conn, string businessName)
    {
        var id = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO public.tenants (id, business_name, is_active, created_at)
            VALUES (@id, @businessName, true, now())
            """,
            new { id, businessName });
        return id;
    }

    private static async Task SeedAuditLogAsync(
        NpgsqlConnection conn, Guid userId, string action, string entityType, Guid entityId,
        Guid? tenantId = null, string? beforeSnapshot = null, string? afterSnapshot = null)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO public.audit_logs (id, user_id, tenant_id, action, entity_type, entity_id, before_snapshot, after_snapshot, created_at)
            VALUES (gen_random_uuid(), @userId, @tenantId, @action, @entityType, @entityId, @beforeSnapshot::jsonb, @afterSnapshot::jsonb, now())
            """,
            new { userId, tenantId, action, entityType, entityId, beforeSnapshot, afterSnapshot });
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, HttpClient supabaseHttp, Guid? tenantId, params Guid[] authUserIds)
    {
        foreach (var id in authUserIds)
        {
            await conn.ExecuteAsync("DELETE FROM public.audit_logs WHERE user_id = @id", new { id });
            await DeleteAuthUserAsync(supabaseHttp, id);
        }

        if (tenantId.HasValue)
            await conn.ExecuteAsync("DELETE FROM public.tenants WHERE id = @id", new { id = tenantId.Value });
    }

    /// <summary>
    /// Scenario 1 — GET .../activity returns only entries performed by the requested
    /// agent, each carrying timestamp, action, entity type, entity ID, and tenant name.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_ReturnsOnlyThisAgentsEntriesWithRequiredFields()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var agentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, agentId, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent", "support_agent");

        var otherAgentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-other-{suffix}@gmail.com", "QA Other Agent");
        await SeedAdminUserAsync(conn, otherAgentId, $"boon.quitoriano+qa-other-{suffix}@gmail.com", "QA Other Agent", "support_agent");

        var tenantId = await SeedTenantAsync(conn, $"QA Tenant {suffix}");

        try
        {
            await SeedAuditLogAsync(conn, agentId, "UPDATE", "Invoice", Guid.NewGuid(), tenantId,
                beforeSnapshot: "{\"status\":\"draft\"}", afterSnapshot: "{\"status\":\"sent\"}");
            await SeedAuditLogAsync(conn, otherAgentId, "UPDATE", "Invoice", Guid.NewGuid(), tenantId);

            var client = BuildPortalClient(callerId);
            var response = await client.GetAsync($"/api/admin/portal-users/{agentId}/activity");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            var entries = json.GetProperty("entries");

            Assert.Equal(1, json.GetProperty("totalCount").GetInt32());

            var entry = entries.EnumerateArray().Single();
            Assert.True(entry.TryGetProperty("performedAt", out _), "Entry must include performedAt");
            Assert.True(entry.TryGetProperty("action", out _), "Entry must include action");
            Assert.True(entry.TryGetProperty("entityType", out _), "Entry must include entityType");
            Assert.True(entry.TryGetProperty("entityId", out _), "Entry must include entityId");
            Assert.True(entry.TryGetProperty("tenantId", out _), "Entry must include tenantId");
            Assert.Equal($"QA Tenant {suffix}", entry.GetProperty("tenantName").GetString());
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, tenantId, callerId, agentId, otherAgentId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_UnknownAgent_Returns404()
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
            var response = await client.GetAsync($"/api/admin/portal-users/{Guid.NewGuid()}/activity");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, null, callerId);
        }
    }

    /// <summary>
    /// Scenario 2 — Filtering by action=PLAN_OVERRIDE returns only that agent's
    /// plan override actions, excluding all other action types.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_FilterByPlanOverride_ReturnsOnlyPlanOverrideEntries()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var agentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, agentId, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent", "admin");

        var tenantId = await SeedTenantAsync(conn, $"QA Tenant {suffix}");

        try
        {
            await SeedAuditLogAsync(conn, agentId, "PLAN_OVERRIDE", "Tenant", tenantId, tenantId);
            await SeedAuditLogAsync(conn, agentId, "UPDATE", "Invoice", Guid.NewGuid(), tenantId);

            var client = BuildPortalClient(callerId);
            var response = await client.GetAsync($"/api/admin/portal-users/{agentId}/activity?action=PLAN_OVERRIDE");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            var entries = json.GetProperty("entries");

            Assert.Equal(1, json.GetProperty("totalCount").GetInt32());
            foreach (var entry in entries.EnumerateArray())
            {
                Assert.Equal("PLAN_OVERRIDE", entry.GetProperty("action").GetString());
            }
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, tenantId, callerId, agentId);
        }
    }

    /// <summary>
    /// Scenario 3 — The response surfaces privileged actions (PLAN_OVERRIDE,
    /// PORTAL_USER_SUSPENDED, TENANT_SUSPENDED) with their action field intact so
    /// the frontend can apply the amber left-border highlight per action.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_PrivilegedActions_AreReturnedWithActionIntact()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var agentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, agentId, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent", "admin");

        var tenantId = await SeedTenantAsync(conn, $"QA Tenant {suffix}");
        var suspendedTargetId = Guid.NewGuid();

        try
        {
            await SeedAuditLogAsync(conn, agentId, "PLAN_OVERRIDE", "Tenant", tenantId, tenantId);
            await SeedAuditLogAsync(conn, agentId, "TENANT_SUSPENDED", "Tenant", tenantId, tenantId);
            await SeedAuditLogAsync(conn, agentId, "PORTAL_USER_SUSPENDED", "PortalUser", suspendedTargetId);

            var client = BuildPortalClient(callerId);
            var response = await client.GetAsync($"/api/admin/portal-users/{agentId}/activity");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            var actions = json.GetProperty("entries").EnumerateArray()
                .Select(e => e.GetProperty("action").GetString())
                .ToHashSet();

            Assert.Contains("PLAN_OVERRIDE", actions);
            Assert.Contains("TENANT_SUSPENDED", actions);
            Assert.Contains("PORTAL_USER_SUSPENDED", actions);

            // Summary aggregate counts back these privileged actions for the stat row.
            Assert.Equal(1, json.GetProperty("summary").GetProperty("planOverrides").GetInt32());
            Assert.Equal(2, json.GetProperty("summary").GetProperty("suspensions").GetInt32());
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, tenantId, callerId, agentId);
        }
    }

    /// <summary>
    /// Scenario 4 — Export returns a CSV file scoped to the agent, with the
    /// correct content-type and header row.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_ReturnsTextCsvContentTypeAndHeaderRow()
    {
        Skip.IfNot(HasSupabaseCredentials(), "SUPABASE_URL/SUPABASE_SERVICE_ROLE_KEY/DATABASE_URL not configured — skipping integration test");

        var supabaseHttp = new HttpClient();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var callerId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin");
        await SeedAdminUserAsync(conn, callerId, $"boon.quitoriano+qa-caller-{suffix}@gmail.com", "QA Caller Admin", "admin");

        var agentId = await CreateAuthUserAsync(supabaseHttp, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent");
        await SeedAdminUserAsync(conn, agentId, $"boon.quitoriano+qa-agent-{suffix}@gmail.com", "QA Target Agent", "support_agent");

        var tenantId = await SeedTenantAsync(conn, $"QA Tenant {suffix}");

        try
        {
            await SeedAuditLogAsync(conn, agentId, "UPDATE", "Invoice", Guid.NewGuid(), tenantId);

            var client = BuildPortalClient(callerId);
            var response = await client.GetAsync($"/api/admin/portal-users/{agentId}/activity/export");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);

            var disposition = response.Content.Headers.ContentDisposition?.FileName ?? "";
            Assert.Contains(agentId.ToString(), disposition);

            var csv = await response.Content.ReadAsStringAsync();
            var first = csv.Split('\n')[0].Trim();

            Assert.Contains("Timestamp (UTC)", first);
            Assert.Contains("Action", first);
            Assert.Contains("Entity Type", first);
            Assert.Contains("Entity ID", first);
            Assert.Contains("Tenant", first);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, tenantId, callerId, agentId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_UnknownAgent_Returns404()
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
            var response = await client.GetAsync($"/api/admin/portal-users/{Guid.NewGuid()}/activity/export");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(conn, supabaseHttp, null, callerId);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task<JsonElement> ParseJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement;
    }
}
