using System.Net;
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
/// Feature: Tenant Error Log View
///
///   Scenario: Viewing errors for a tenant
///     Given the admin views the Overview tab for a tenant
///     When errors exist for that tenant in the last 30 days
///     Then an Errors section shows the count and most recent 10 errors
///     And each error shows: timestamp, error type, endpoint or job name, message, and HTTP status if applicable
///
///   Scenario: No errors in the last 30 days
///     Given the tenant has had no errors recently
///     When the admin views the Overview tab
///     Then the Errors section shows "No errors in the last 30 days"
///
///   Scenario: Failed background job visible
///     Given a recurring invoice job failed for a tenant
///     When the admin views the errors
///     Then the failed job appears with job_type='RecurringInvoice', error message, and timestamp
/// </summary>
public class TenantErrorLogBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TenantErrorLogBddTests(WebApplicationFactory<Program> factory)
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
            "backend", "Controllers", "Admin", "AdminTenantsController.cs"));
        return File.ReadAllText(path);
    }

    [Fact]
    public void Scenario1_ErrorsQuery_ScopedToTenantId()
    {
        var src = ControllerSource();
        Assert.Contains("WHERE tenant_id = @TenantId AND occurred_at >= @Since", src);
    }

    [Fact]
    public void Scenario1_ErrorsQuery_OrderedNewestFirst()
    {
        var src = ControllerSource();
        Assert.Contains("FROM public.app_errors", src);
        Assert.Contains("ORDER BY occurred_at DESC", src);
    }

    [Fact]
    public void Scenario1_ErrorsResponse_IncludesAllRequiredFields()
    {
        var src = ControllerSource();
        Assert.Contains("AS ErrorType", src);
        Assert.Contains("AS Source", src);
        Assert.Contains("AS Message", src);
        Assert.Contains("AS HttpStatus", src);
        Assert.Contains("AS OccurredAt", src);
    }

    [Fact]
    public void Scenario1_ErrorsEndpoint_DefaultsToThirtyDays()
    {
        var src = ControllerSource();
        Assert.Contains("int days = 30", src);
    }

    [Fact]
    public void Scenario1_ErrorsEndpoint_CapsDaysAtOneYear()
    {
        var src = ControllerSource();
        Assert.Contains("days > 365", src);
    }

    /// <summary>
    /// Scenario: Failed background job visible — verifies the wiring itself, not just
    /// the read path. The catch block in RecurringInvoiceService must call
    /// IErrorLoggingService.LogAsync with the service's own name as the source,
    /// so failures surface under a recognizable job identifier.
    /// </summary>
    [Fact]
    public void Scenario3_RecurringInvoiceService_LogsFailureViaErrorLoggingService()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "backend", "Services", "RecurringInvoiceService.cs"));
        var src = File.ReadAllText(path);

        Assert.Contains("errorLoggingService.LogAsync", src);
        Assert.Contains("nameof(RecurringInvoiceService)", src);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Route and authorisation unit tests — no database required
    // ═══════════════════════════════════════════════════════════════════════════

    private static readonly Guid KnownTenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ErrorsEndpoint_WithoutAuth_Returns401()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = _factory.CreateClient();
        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/errors");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetErrors_UnknownTenant_Returns404()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{Guid.NewGuid()}/errors");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Integration tests — require DATABASE_URL/CONNECTION_STRING; seed real rows
    // ═══════════════════════════════════════════════════════════════════════════

    private static string? ConnectionString =>
        Environment.GetEnvironmentVariable("DATABASE_URL")
        ?? Environment.GetEnvironmentVariable("CONNECTION_STRING");

    private static async Task<Guid> SeedTenantAsync(NpgsqlConnection conn)
    {
        var tenantId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, now(), now())
            """,
            new { TenantId = tenantId, Slug = $"error-log-test-{tenantId:N}" });
        return tenantId;
    }

    private static async Task SeedErrorAsync(
        NpgsqlConnection conn, Guid tenantId, string errorType, string source, string message, int? httpStatus)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO app_errors (id, tenant_id, error_type, source, message, http_status, occurred_at)
            VALUES (@Id, @TenantId, @ErrorType, @Source, @Message, @HttpStatus, now())
            """,
            new { Id = Guid.NewGuid(), TenantId = tenantId, ErrorType = errorType, Source = source, Message = message, HttpStatus = httpStatus });
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM app_errors WHERE tenant_id = @TenantId;
            DELETE FROM tenants WHERE id = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    /// <summary>
    /// Scenario: Viewing errors for a tenant — count and entries with all required fields.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetErrors_ReturnsCountAndEntriesWithRequiredFields()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);
        await SeedErrorAsync(conn, tenantId, "NullReferenceException", "/api/invoices/123", "Object reference not set.", 500);

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            Assert.Equal(1, json.GetProperty("count").GetInt32());

            var first = json.GetProperty("errors").EnumerateArray().First();

            Assert.True(first.TryGetProperty("occurredAt", out _), "Entry must include occurredAt");
            Assert.True(first.TryGetProperty("errorType", out _), "Entry must include errorType");
            Assert.True(first.TryGetProperty("source", out _), "Entry must include source");
            Assert.True(first.TryGetProperty("message", out _), "Entry must include message");
            Assert.True(first.TryGetProperty("httpStatus", out _), "Entry must include httpStatus");

            Assert.Equal("NullReferenceException", first.GetProperty("errorType").GetString());
            Assert.Equal("/api/invoices/123", first.GetProperty("source").GetString());
            Assert.Equal("Object reference not set.", first.GetProperty("message").GetString());
            Assert.Equal(500, first.GetProperty("httpStatus").GetInt32());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetErrors_OrderedNewestFirst()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);
        await SeedErrorAsync(conn, tenantId, "OlderError", "svc-a", "first", null);
        await Task.Delay(50); // ensure a distinct, later occurred_at for the second row
        await SeedErrorAsync(conn, tenantId, "NewerError", "svc-b", "second", null);

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            var errors = json.GetProperty("errors").EnumerateArray().ToList();

            Assert.Equal(2, errors.Count);
            Assert.Equal("NewerError", errors[0].GetProperty("errorType").GetString());
            Assert.Equal("OlderError", errors[1].GetProperty("errorType").GetString());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetErrors_MostRecentTenEntriesReturnedFirst()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);
        for (var i = 0; i < 12; i++)
        {
            await SeedErrorAsync(conn, tenantId, $"Error{i}", "svc", $"failure {i}", null);
            await Task.Delay(10);
        }

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            Assert.Equal(12, json.GetProperty("count").GetInt32());

            // The Overview tab only renders the first 10 of the returned (newest-first) list,
            // so the most recently seeded error must be the very first entry.
            var errors = json.GetProperty("errors").EnumerateArray().ToList();
            Assert.Equal("Error11", errors[0].GetProperty("errorType").GetString());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    /// <summary>
    /// Scenario: No errors in the last 30 days — count is 0 and the entries array is
    /// empty, which is what drives the frontend's "No errors in the last 30 days" state.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_NoRecentErrors_ReturnsZeroCountAndEmptyList()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            Assert.Equal(0, json.GetProperty("count").GetInt32());
            Assert.Equal(0, json.GetProperty("errors").GetArrayLength());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_ErrorOlderThanThirtyDays_IsExcludedFromDefaultWindow()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);

        // Seed an error 45 days old — outside the default 30-day window.
        await conn.ExecuteAsync(
            """
            INSERT INTO app_errors (id, tenant_id, error_type, source, message, occurred_at)
            VALUES (@Id, @TenantId, 'StaleError', 'svc', 'old failure', now() - interval '45 days')
            """,
            new { Id = Guid.NewGuid(), TenantId = tenantId });

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            Assert.Equal(0, json.GetProperty("count").GetInt32());
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    /// <summary>
    /// Scenario: Failed background job visible — a RecurringInvoiceService failure
    /// logged via ErrorLoggingService.LogAsync appears in the tenant's error log
    /// with its job source, message and timestamp.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_FailedRecurringInvoiceJob_AppearsInErrorLog()
    {
        Skip.If(ConnectionString is null, "DATABASE_URL not configured — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);
        await SeedErrorAsync(conn, tenantId, "InvalidOperationException", "RecurringInvoiceService",
            "Failed to generate recurring invoice for schedule.", null);

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/errors");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var json = await ParseJsonAsync(response);
            var first = json.GetProperty("errors").EnumerateArray().First();

            Assert.Equal("RecurringInvoiceService", first.GetProperty("source").GetString());
            Assert.Equal("Failed to generate recurring invoice for schedule.", first.GetProperty("message").GetString());
            Assert.True(first.TryGetProperty("occurredAt", out _), "Entry must include a timestamp");

            // Background job failures have no HTTP status, unlike request-path errors.
            Assert.True(first.TryGetProperty("httpStatus", out var httpStatus));
            Assert.Equal(JsonValueKind.Null, httpStatus.ValueKind);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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

    private static bool HasDatabaseUrl() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABASE_URL"))
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CONNECTION_STRING"));

    private static async Task<JsonElement> ParseJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement;
    }
}
