using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
/// Feature: Manual Subscription Management
///
///   Scenario: Manually upgrading a tenant's plan
///     Given a tenant is on the Starter plan
///     When the admin selects "Override Plan" and sets it to Pro with an expiry date
///     Then the tenant's plan is updated in the database
///     And an audit log entry is written with admin_id, action='PLAN_OVERRIDE', old_plan, new_plan, reason
///     And the tenant sees the updated plan in their app
///
///   Scenario: Suspending a tenant account
///     Given an active tenant account
///     When the admin clicks Suspend Account and provides a reason
///     Then is_active is set to false on the tenant
///     And a suspension reason and suspended_at are recorded
///     And the tenant's users receive a 403 on all API calls
///
///   Scenario: Reinstating a suspended account
///     Given a suspended tenant
///     When the admin clicks Reinstate Account
///     Then is_active is set to true, suspended_at and suspension_reason are cleared
///     And the tenant's users can log in again
///
///   Scenario: All admin actions require a reason field
///     Given the admin is about to perform a plan override or suspension
///     When the reason field is empty
///     Then the API rejects the request with 400 (the frontend additionally disables Confirm)
/// </summary>
public class SubscriptionManagementBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SubscriptionManagementBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool HasDatabaseUrl() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABASE_URL"))
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CONNECTION_STRING"));

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("DATABASE_URL")
        ?? Environment.GetEnvironmentVariable("CONNECTION_STRING")
        ?? throw new InvalidOperationException("DATABASE_URL not configured.");

    private static async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        return conn;
    }

    private static async Task<(Guid TenantId, string Slug)> SeedTenantAsync(NpgsqlConnection conn, bool isActive = true)
    {
        var tenantId = Guid.NewGuid();
        var slug = $"subscription-mgmt-test-{tenantId:N}";

        await conn.ExecuteAsync(
            """
            INSERT INTO public.tenants (id, name, slug, is_active, created_at, updated_at)
            VALUES (@TenantId, 'Subscription Mgmt Test Co', @Slug, @IsActive, now(), now())
            """,
            new { TenantId = tenantId, Slug = slug, IsActive = isActive });

        await conn.ExecuteAsync(
            """
            INSERT INTO public.tenant_subscriptions (id, tenant_id, plan_tier, status, created_at, updated_at)
            VALUES (gen_random_uuid(), @TenantId, 'starter', 'active', now(), now())
            """,
            new { TenantId = tenantId });

        return (tenantId, slug);
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM audit_logs             WHERE tenant_id = @TenantId;
            DELETE FROM tenant_subscriptions   WHERE tenant_id = @TenantId;
            DELETE FROM tenants                WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    private HttpClient BuildAdminClient()
    {
        return _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("DATABASE_URL",
                    Environment.GetEnvironmentVariable("DATABASE_URL")
                    ?? "Host=localhost;Database=stub;Username=stub;Password=stub");
                builder.UseSetting("SUPABASE_URL",
                    Environment.GetEnvironmentVariable("SUPABASE_URL")
                    ?? "https://stub.supabase.co");
                builder.UseSetting("SUPABASE_JWT_SECRET",
                    Environment.GetEnvironmentVariable("SUPABASE_JWT_SECRET")
                    ?? Convert.ToBase64String(new byte[64]));

                builder.ConfigureServices(services =>
                {
                    services.AddAuthentication("Test")
                        .AddScheme<AuthenticationSchemeOptions, TestAdminAuthHandler>("Test", _ => { });

                    services.PostConfigure<AuthorizationOptions>(opts =>
                    {
                        opts.DefaultPolicy = new AuthorizationPolicyBuilder("Test")
                            .RequireAuthenticatedUser()
                            .Build();
                        opts.AddPolicy(Policies.AdminOnly,
                            p => p.AddAuthenticationSchemes("Test")
                                  .AddRequirements(new AdminRequirement()));
                    });

                    services.AddSingleton<IAuthorizationHandler, AdminRequirementHandler>();
                });
            })
            .CreateClient();
    }

    private HttpClient BuildAnonymousClient() => _factory.CreateClient();

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Manually upgrading a tenant's plan
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task PlanOverride_UpdatesTenantAndSubscriptionPlanTier()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn);

        try
        {
            var client = BuildAdminClient();
            var expiresAt = DateTime.UtcNow.AddMonths(1);

            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/plan-override",
                new { new_plan = "Pro", expires_at = expiresAt, reason = "Customer requested upgrade during promo" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var planTier = await conn.ExecuteScalarAsync<string>(
                "SELECT plan_tier FROM public.tenant_subscriptions WHERE tenant_id = @TenantId",
                new { TenantId = tenantId });
            Assert.Equal("Pro", planTier);

            var overrideTier = await conn.ExecuteScalarAsync<string>(
                "SELECT plan_override_tier FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });
            Assert.Equal("Pro", overrideTier);

            var overrideExpiresAt = await conn.ExecuteScalarAsync<DateTime?>(
                "SELECT plan_override_expires_at FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });
            Assert.NotNull(overrideExpiresAt);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task PlanOverride_WritesAuditLogWithActionAndReason()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn);

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/plan-override",
                new { new_plan = "Business", expires_at = (DateTime?)null, reason = "Annual contract negotiated manually" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await conn.QuerySingleOrDefaultAsync(
                """
                SELECT action, entity_type, before_snapshot, after_snapshot
                FROM audit_logs
                WHERE tenant_id = @TenantId AND action = 'PLAN_OVERRIDE'
                ORDER BY created_at DESC
                LIMIT 1
                """,
                new { TenantId = tenantId });

            Assert.NotNull(row);
            Assert.Equal("TenantPlan", (string)row!.entity_type);

            var after = JsonDocument.Parse((string)row.after_snapshot).RootElement;
            Assert.Equal("Business", after.GetProperty("planTier").GetString());
            Assert.Equal("Annual contract negotiated manually", after.GetProperty("reason").GetString());

            var before = JsonDocument.Parse((string)row.before_snapshot).RootElement;
            Assert.Equal("starter", before.GetProperty("planTier").GetString());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task PlanOverride_InvalidPlanTier_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn);

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/plan-override",
                new { new_plan = "Ultimate", expires_at = (DateTime?)null, reason = "Not a real tier" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Suspending a tenant account
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Suspend_SetsIsActiveFalseAndRecordsReasonAndTimestamp()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn, isActive: true);

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/suspend",
                new { reason = "Non-payment after two reminders" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await conn.QuerySingleAsync(
                "SELECT is_active, suspension_reason, suspended_at FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });

            Assert.False((bool)row.is_active);
            Assert.Equal("Non-payment after two reminders", (string)row.suspension_reason);
            Assert.NotNull(row.suspended_at);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Suspend_WithoutReason_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn, isActive: true);

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/suspend",
                new { reason = "" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var isActive = await conn.ExecuteScalarAsync<bool>(
                "SELECT is_active FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });
            Assert.True(isActive, "Tenant must not be suspended when the reason is missing.");
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Suspend_WritesAuditLogEntry()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn, isActive: true);

        try
        {
            var client = BuildAdminClient();
            await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/suspend",
                new { reason = "Fraudulent activity reported" });

            var count = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit_logs WHERE tenant_id = @TenantId AND action = 'SUSPEND' AND entity_type = 'Tenant'",
                new { TenantId = tenantId });
            Assert.Equal(1, count);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Suspend_TenantUsersReceive403OnApiCalls()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, slug) = await SeedTenantAsync(conn, isActive: true);

        try
        {
            var adminClient = BuildAdminClient();
            var suspendResponse = await adminClient.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/suspend",
                new { reason = "Chargeback dispute under review" });
            Assert.Equal(HttpStatusCode.OK, suspendResponse.StatusCode);

            // Tenant-scoped API calls resolve the tenant purely from the header —
            // TenantMiddleware rejects suspended tenants before authentication/authorization runs.
            var tenantClient = BuildAnonymousClient();
            tenantClient.DefaultRequestHeaders.Add("X-Tenant-Slug", slug);

            var response = await tenantClient.GetAsync("/clients");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Account suspended", body.GetProperty("error").GetString());
            Assert.Equal("Chargeback dispute under review", body.GetProperty("reason").GetString());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Reinstating a suspended account
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Reinstate_ClearsIsActiveSuspensionReasonAndSuspendedAt()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn, isActive: false);
        await conn.ExecuteAsync(
            "UPDATE public.tenants SET suspension_reason = 'Prior suspension', suspended_at = now() WHERE id = @TenantId",
            new { TenantId = tenantId });

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsync($"/api/admin/tenants/{tenantId}/reinstate", null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await conn.QuerySingleAsync(
                "SELECT is_active, suspension_reason, suspended_at FROM public.tenants WHERE id = @TenantId",
                new { TenantId = tenantId });

            Assert.True((bool)row.is_active);
            Assert.Null(row.suspension_reason);
            Assert.Null(row.suspended_at);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Reinstate_TenantUsersNoLongerReceive403()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, slug) = await SeedTenantAsync(conn, isActive: false);
        await conn.ExecuteAsync(
            "UPDATE public.tenants SET suspension_reason = 'Prior suspension', suspended_at = now() WHERE id = @TenantId",
            new { TenantId = tenantId });

        try
        {
            var adminClient = BuildAdminClient();
            var reinstateResponse = await adminClient.PostAsync($"/api/admin/tenants/{tenantId}/reinstate", null);
            Assert.Equal(HttpStatusCode.OK, reinstateResponse.StatusCode);

            var tenantClient = BuildAnonymousClient();
            tenantClient.DefaultRequestHeaders.Add("X-Tenant-Slug", slug);

            var response = await tenantClient.GetAsync("/clients");

            // No longer blocked by the suspension check — falls through to normal
            // auth handling (401, since no JWT was supplied), never 403 "Account suspended".
            Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Reinstate_WritesAuditLogEntry()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn, isActive: false);

        try
        {
            var client = BuildAdminClient();
            await client.PostAsync($"/api/admin/tenants/{tenantId}/reinstate", null);

            var count = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM audit_logs WHERE tenant_id = @TenantId AND action = 'REINSTATE' AND entity_type = 'Tenant'",
                new { TenantId = tenantId });
            Assert.Equal(1, count);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: All admin actions require a reason field
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task PlanOverride_WithoutReason_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        using var conn = await OpenConnectionAsync();
        var (tenantId, _) = await SeedTenantAsync(conn);

        try
        {
            var client = BuildAdminClient();
            var response = await client.PostAsJsonAsync(
                $"/api/admin/tenants/{tenantId}/plan-override",
                new { new_plan = "Pro", expires_at = (DateTime?)null, reason = "" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var planTier = await conn.ExecuteScalarAsync<string>(
                "SELECT plan_tier FROM public.tenant_subscriptions WHERE tenant_id = @TenantId",
                new { TenantId = tenantId });
            Assert.Equal("starter", planTier);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }
}
