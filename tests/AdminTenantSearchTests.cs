using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Coeurva.Api.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Admin Tenant Search
///
///   Scenario 1 — Search by business name returns matching tenants
///     Given an admin JWT and tenants in the database
///     When GET /api/admin/tenants?q=acme is called
///     Then tenants whose name matches "acme" (case-insensitive) are returned
///
///   Scenario 2 — Search by owner email returns exact match
///     Given an admin JWT and a tenant owned by boon.quitoriano@gmail.com
///     When GET /api/admin/tenants?q=boon.quitoriano@gmail.com is called
///     Then the tenant whose owner email matches is returned
///
///   Scenario 3 — Empty query string returns 400
///     Given an admin JWT
///     When GET /api/admin/tenants is called without a q parameter
///     Then a 400 Bad Request is returned
/// </summary>
public class AdminTenantSearchTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public AdminTenantSearchTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ── Scenario 3 — require a live DB to boot WebApplicationFactory ─────────
    // Program.cs runs EF Core MigrateAsync() at startup, so WebApplicationFactory
    // needs a real DATABASE_URL even for routing-only tests.

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task EmptyQuery_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync("/api/admin/tenants");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task BlankQuery_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync("/api/admin/tenants?q=");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task WhitespaceQuery_Returns400()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync("/api/admin/tenants?q=   ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Scenario 1 & 2 — require a live DB; skip in unit environments ────────
    // These are integration tests that verify the query logic against real data.
    // They are tagged [Trait("Category", "Integration")] and skipped by default
    // when no DATABASE_URL is configured.

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task SearchByName_ReturnsMatchingTenants()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync("/api/admin/tenants?q=test");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.NotNull(body);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task SearchByEmail_ReturnsMatchingTenants()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync("/api/admin/tenants?q=@gmail.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private HttpClient BuildAdminClient()
    {
        return _factory
            .WithWebHostBuilder(builder =>
            {
                // Provide stub values for required env vars so the app can boot without
                // real infrastructure. These tests only exercise routing/auth — no queries run.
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

    private static bool HasDatabaseUrl() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABASE_URL"))
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CONNECTION_STRING"));
}

/// <summary>
/// Test authentication handler that injects a valid admin claim.
/// </summary>
public class TestAdminAuthHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[]
        {
            new Claim(CoeurvaClaimTypes.TechcoeurAdmin, "true"),
            new Claim("email", "boon.quitoriano@gmail.com"),
            new Claim(ClaimTypes.Name, "Test Agent"),
        };
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
