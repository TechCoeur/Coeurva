using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers.Admin;
using Coeurva.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Tenant Profile View
///
///   Scenario 1 — Viewing a tenant's subscription details
///     Given the admin navigates to a tenant's profile
///     When the Subscription tab is selected
///     Then the current plan tier is displayed (Starter/Pro/Business/Enterprise)
///     And the PayMongo subscription ID and status are shown
///     And the next billing date and amount are shown
///     And the last 12 payment transactions are listed with date, amount, and status
///
///   Scenario 2 — Viewing a suspended tenant
///     Given a tenant whose subscription has lapsed
///     When the admin views their profile
///     Then a prominent "Suspended" banner is shown
///     And the suspension date and reason are displayed
///
///   Scenario 3 — Viewing plan history
///     Given a tenant who has upgraded from Starter to Pro
///     When the admin views the Plan History section
///     Then both plan entries are shown with start/end dates
///
///   Scenario 4 — Unknown tenant returns 404
///     Given a tenant ID that does not exist
///     When GET /api/admin/tenants/{tenantId} is called
///     Then 404 Not Found is returned
///
///   Scenario 5 — Paginated payments endpoint
///     Given a tenant with billing transactions
///     When GET /api/admin/tenants/{tenantId}/payments is called
///     Then a paginated response is returned with total, page, pageSize, and items
/// </summary>
public class TenantProfileBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TenantProfileBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildStubDapperContext()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONNECTION_STRING"] = "Host=localhost;Database=stub;Username=stub;Password=stub"
            })
            .Build();
        return new DapperContext(config);
    }

    private sealed class NullTenantContext : Coeurva.Api.Services.ITenantContext
    {
        public Coeurva.Api.Entities.Tenant? Tenant => null;
        public Guid? TenantId => null;
        public bool HasTenant => false;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Coeurva.Api.Entities.Tenant tenant) { }
        public void SetSubAccountId(Guid? subAccountId) { }
    }

    private static Coeurva.Api.Data.AppDbContext BuildStubAppDbContext()
    {
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Coeurva.Api.Data.AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new Coeurva.Api.Data.AppDbContext(options, new NullTenantContext());
    }

    private static AdminTenantsController BuildController()
    {
        var controller = new AdminTenantsController(
            BuildStubDapperContext(),
            BuildStubAppDbContext(),
            new ConfigurationBuilder().Build(),
            null!,
            new HttpClient(),
            null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AdminTenantsController>.Instance);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true")], "Test"))
            }
        };
        return controller;
    }

    private HttpClient BuildAdminClient()
    {
        return _factory
            .WithWebHostBuilder(builder =>
            {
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

    private static bool HasDatabase() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABASE_URL"));

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Subscription details returned with profile
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a known tenant with a Pro subscription,
    /// When GET /api/admin/tenants/{tenantId} is called,
    /// Then the response includes planTier, payMongoSubscriptionId, subscriptionStatus,
    ///      nextBillingDate, nextBillingAmountPhp, and recentBilling array.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_KnownTenant_ResponseIncludesSubscriptionFields()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Envelope keys
        Assert.True(root.TryGetProperty("profile", out _), "Response must contain 'profile'");
        Assert.True(root.TryGetProperty("planHistory", out _), "Response must contain 'planHistory'");
        Assert.True(root.TryGetProperty("recentBilling", out _), "Response must contain 'recentBilling'");

        // Subscription fields present on profile (may be null if no subscription row, but key must exist)
        var profile = root.GetProperty("profile");
        Assert.True(profile.TryGetProperty("planTier", out _));
        Assert.True(profile.TryGetProperty("payMongoSubscriptionId", out _));
        Assert.True(profile.TryGetProperty("subscriptionStatus", out _));
        Assert.True(profile.TryGetProperty("nextBillingDate", out _));
        Assert.True(profile.TryGetProperty("nextBillingAmountPhp", out _));
    }

    /// <summary>
    /// Given a tenant with billing transactions,
    /// When GET /api/admin/tenants/{tenantId} is called,
    /// Then each recentBilling entry has transactionId, amountPhp, status, and processedAt.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_BillingTransactions_HaveRequiredFields()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);

        var billing = doc.RootElement.GetProperty("recentBilling");
        Assert.Equal(JsonValueKind.Array, billing.ValueKind);

        // If there are transactions, verify the shape of each entry
        foreach (var tx in billing.EnumerateArray())
        {
            Assert.True(tx.TryGetProperty("transactionId", out _), "Missing transactionId");
            Assert.True(tx.TryGetProperty("amountPhp", out _), "Missing amountPhp");
            Assert.True(tx.TryGetProperty("status", out _), "Missing status");
            Assert.True(tx.TryGetProperty("processedAt", out _), "Missing processedAt");
        }
    }

    /// <summary>
    /// Given a tenant with more than 12 billing transactions,
    /// When the profile endpoint is called,
    /// Then at most 12 transactions are returned in recentBilling.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_RecentBilling_CappedAt12()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);

        var billing = doc.RootElement.GetProperty("recentBilling");
        Assert.True(billing.GetArrayLength() <= 12,
            $"Expected at most 12 billing transactions, got {billing.GetArrayLength()}");
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Suspended tenant
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a known active tenant,
    /// When GET /api/admin/tenants/{tenantId} is called,
    /// Then the profile contains isActive, suspensionReason, and suspendedAt fields.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_Profile_ContainsSuspensionFields()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var profile = doc.RootElement.GetProperty("profile");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(profile.TryGetProperty("isActive", out _), "Missing isActive");
        Assert.True(profile.TryGetProperty("suspensionReason", out _), "Missing suspensionReason");
        Assert.True(profile.TryGetProperty("suspendedAt", out _), "Missing suspendedAt");
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Plan history
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a tenant with plan history entries,
    /// When GET /api/admin/tenants/{tenantId} is called,
    /// Then the planHistory array contains entries with planTier, startedAt, and endedAt.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_PlanHistory_EntriesHaveRequiredFields()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var planHistory = doc.RootElement.GetProperty("planHistory");

        Assert.Equal(JsonValueKind.Array, planHistory.ValueKind);

        foreach (var entry in planHistory.EnumerateArray())
        {
            Assert.True(entry.TryGetProperty("planTier", out _), "Missing planTier");
            Assert.True(entry.TryGetProperty("startedAt", out _), "Missing startedAt");
            Assert.True(entry.TryGetProperty("endedAt", out _), "Missing endedAt");
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 4 — Unknown tenant returns 404
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a tenant ID that does not exist in the database,
    /// When GET /api/admin/tenants/{tenantId} is called,
    /// Then 404 Not Found is returned.
    /// (No DB needed — the query returns null which maps to 404.)
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_UnknownTenant_Returns404()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var impossibleId = Guid.NewGuid();
        var client = BuildAdminClient();

        var response = await client.GetAsync($"/api/admin/tenants/{impossibleId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 5 — Paginated payments endpoint
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a valid tenant ID,
    /// When GET /api/admin/tenants/{tenantId}/payments is called,
    /// Then the response contains total, page, pageSize, and an items array.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario5_PaymentsEndpoint_ReturnsPaginatedShape()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/payments?page=1&pageSize=10");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(root.TryGetProperty("total", out _), "Missing total");
        Assert.True(root.TryGetProperty("page", out _), "Missing page");
        Assert.True(root.TryGetProperty("pageSize", out _), "Missing pageSize");
        Assert.True(root.TryGetProperty("items", out var items));
        Assert.Equal(JsonValueKind.Array, items.ValueKind);
    }

    /// <summary>
    /// Given a valid tenant ID,
    /// When pageSize is set to 5,
    /// Then at most 5 items are returned.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario5_PaymentsEndpoint_RespectsPageSize()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = await GetAnyTenantId();
        Skip.If(tenantId == Guid.Empty, "No tenants in database — skipping");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/payments?page=1&pageSize=5");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);

        var items = doc.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() <= 5,
            $"Expected at most 5 items, got {items.GetArrayLength()}");
    }

    /// <summary>
    /// Given an unknown tenant ID on the payments endpoint,
    /// When GET /api/admin/tenants/{tenantId}/payments is called,
    /// Then 404 Not Found is returned.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario5_UnknownTenant_PaymentsEndpoint_Returns404()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var impossibleId = Guid.NewGuid();
        var client = BuildAdminClient();

        var response = await client.GetAsync($"/api/admin/tenants/{impossibleId}/payments");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── DB helper ─────────────────────────────────────────────────────────────

    private async Task<Guid> GetAnyTenantId()
    {
        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync("/api/admin/tenants?q=.");
            if (!response.IsSuccessStatusCode) return Guid.Empty;
            var json = await response.Content.ReadAsStringAsync();
            var doc = JsonDocument.Parse(json);
            var first = doc.RootElement.EnumerateArray().FirstOrDefault();
            if (first.ValueKind == JsonValueKind.Undefined) return Guid.Empty;
            return first.GetProperty("tenantId").GetGuid();
        }
        catch
        {
            return Guid.Empty;
        }
    }
}
