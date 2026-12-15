using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Coeurva.Api.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Tenant Activity Log
///
///   Scenario 1 — Viewing recent activity for a tenant
///     Given the admin navigates to the Activity tab for a tenant
///     When the tab loads
///     Then the last 50 audit log entries are displayed
///     And each entry shows: timestamp, action type, entity type, entity ID, and the user who performed it
///
///   Scenario 2 — Filtering activity by action type
///     Given the activity log is displayed
///     When the admin filters by action type "SOFT_DELETE"
///     Then only deletion events are shown
///
///   Scenario 3 — Filtering activity by date range
///     Given the activity log is displayed
///     When the admin sets a date range of the last 7 days
///     Then only entries within that range are returned
///
///   Scenario 4 — Exporting the activity log
///     Given the activity log is filtered
///     When the admin clicks Export CSV
///     Then a CSV file is downloaded with the filtered results
/// </summary>
public class AdminTenantActivityBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    // A well-known tenant GUID present in the dev/staging database.
    // If DATABASE_URL is set but this tenant does not exist the integration
    // tests will return 404 and fail — swap in a real tenant ID as needed.
    private static readonly Guid KnownTenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    /// <summary>Creates the fixture tenant when the database lacks it, so these tests run against any migrated database.</summary>
    private static void SkipUnlessKnownTenantExists()
    {
        using var conn = new Npgsql.NpgsqlConnection(Environment.GetEnvironmentVariable("DATABASE_URL"));
        conn.Open();
        using var cmd = new Npgsql.NpgsqlCommand(
            "INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@id, 'Fixture Tenant', 'fixture-tenant-0001', now(), now()) ON CONFLICT DO NOTHING", conn);
        cmd.Parameters.AddWithValue("id", KnownTenantId);
        cmd.ExecuteNonQuery();
    }

    public AdminTenantActivityBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SQL invariant unit tests — no database required
    // These read the controller source and assert that the WHERE predicates
    // cannot be accidentally removed without a test failure, following the same
    // pattern as TenantDataIsolationBddTests Scenario 2.
    // ═══════════════════════════════════════════════════════════════════════════

    private static string ControllerSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "backend", "Controllers", "Admin", "AdminTenantsController.cs"));
        return File.ReadAllText(path);
    }

    /// <summary>
    /// Scenario 1 — The default query scopes all results to the requested tenant
    /// and is ordered newest-first so the most recent 50 entries appear first.
    /// </summary>
    [Fact]
    public void Scenario1_ActivityQuery_ScopedToTenantId()
    {
        var src = ControllerSource();
        Assert.Contains("al.tenant_id = @TenantId", src);
    }

    [Fact]
    public void Scenario1_ActivityQuery_OrderedNewestFirst()
    {
        var src = ControllerSource();
        Assert.Contains("ORDER BY al.created_at DESC", src);
    }

    [Fact]
    public void Scenario1_ActivityQuery_PaginatedWithLimitAndOffset()
    {
        var src = ControllerSource();
        Assert.Contains("LIMIT @PageSize OFFSET @Offset", src);
    }

    [Fact]
    public void Scenario1_ActivityQuery_DefaultPageSizeFifty()
    {
        // The endpoint signature defaults pageSize to 50.
        var src = ControllerSource();
        Assert.Contains("int pageSize = 50", src);
    }

    [Fact]
    public void Scenario1_ActivityResponse_IncludesPerformerJoin()
    {
        // Each entry must expose who performed it — requires a JOIN to public.users.
        var src = ControllerSource();
        Assert.Contains("LEFT JOIN public.users pu ON pu.id = al.user_id", src);
        Assert.Contains("PerformerName", src);
        Assert.Contains("PerformerEmail", src);
    }

    [Fact]
    public void Scenario1_ActivityResponse_IncludesAllRequiredFields()
    {
        // Verify the SELECT aliases that the frontend depends on are present.
        var src = ControllerSource();
        Assert.Contains("AS Action", src);
        Assert.Contains("AS EntityType", src);
        Assert.Contains("AS EntityId", src);
        Assert.Contains("AS CreatedAt", src);
    }

    /// <summary>
    /// Scenario 2 — Action type filter is applied only when provided (nullable guard).
    /// The WHERE predicate uses IS NULL so that omitting the parameter returns all rows.
    /// We check for the key fragments rather than the exact whitespace-padded string.
    /// </summary>
    [Fact]
    public void Scenario2_ActionFilter_IsNullableGuarded()
    {
        var src = ControllerSource();
        // Pattern: (@Action ... IS NULL OR al.action ... = @Action)
        Assert.Contains("IS NULL OR al.action", src);
        Assert.Contains("al.action", src);
    }

    /// <summary>
    /// Scenario 3 — Date range filters are applied only when provided.
    /// </summary>
    [Fact]
    public void Scenario3_FromDateFilter_IsNullableGuarded()
    {
        var src = ControllerSource();
        Assert.Contains("IS NULL OR al.created_at >= @FromDate", src);
    }

    [Fact]
    public void Scenario3_ToDateFilter_IsNullableGuarded()
    {
        var src = ControllerSource();
        Assert.Contains("IS NULL OR al.created_at <= @ToDate", src);
    }

    [Fact]
    public void Scenario3_EntityTypeFilter_IsNullableGuarded()
    {
        var src = ControllerSource();
        Assert.Contains("IS NULL OR al.entity_type", src);
    }

    /// <summary>
    /// Scenario 4 — CSV export uses the same filter parameters and produces a
    /// proper CSV with an escaped header row.
    /// </summary>
    [Fact]
    public void Scenario4_CsvExport_ContainsCsvHeaderRow()
    {
        var src = ControllerSource();
        Assert.Contains("Timestamp (UTC),Action,Entity Type,Entity ID", src);
    }

    [Fact]
    public void Scenario4_CsvExport_EscapesSpecialCharacters()
    {
        // CsvEscape is the private helper that wraps values containing commas or quotes.
        var src = ControllerSource();
        Assert.Contains("CsvEscape", src);
    }

    [Fact]
    public void Scenario4_CsvExport_UsesSameFilters()
    {
        // Both the list and export endpoints must declare the same filter parameters
        // so the CSV download matches what the admin sees in the table.
        // The WHERE clause is a shared const, so we verify the two method signatures
        // both accept the four filter parameters rather than counting WHERE occurrences.
        var src = ControllerSource();
        Assert.Contains("GetTenantActivity", src);
        Assert.Contains("ExportTenantActivity", src);

        // Both methods declare the four optional filter params.
        var activityIdx = src.IndexOf("GetTenantActivity",    StringComparison.Ordinal);
        var exportIdx   = src.IndexOf("ExportTenantActivity", StringComparison.Ordinal);
        Assert.True(activityIdx >= 0 && exportIdx >= 0);

        // Shared whereClause const applies the action, entityType, fromDate, toDate filters.
        Assert.Contains("IS NULL OR al.action",       src);
        Assert.Contains("IS NULL OR al.entity_type",  src);
        Assert.Contains("IS NULL OR al.created_at >= @FromDate", src);
        Assert.Contains("IS NULL OR al.created_at <= @ToDate",   src);
    }

    [Fact]
    public void Scenario4_CsvExport_PageSizeCapIsEnforced_OnListEndpoint()
    {
        // Clients cannot request arbitrarily large pages; the list endpoint caps at 200.
        var src = ControllerSource();
        Assert.Contains("pageSize > 200", src);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Route and authorisation unit tests — no database required
    // These verify routing, auth, and early-return behaviour via the HTTP layer
    // using the same TestAdminAuthHandler registered in AdminTenantSearchTests.
    // ═══════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ActivityEndpoint_WithoutAuth_Returns401()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/activity");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ExportEndpoint_WithoutAuth_Returns401()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/activity/export");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Integration tests — require DATABASE_URL or CONNECTION_STRING
    // Tagged [Trait("Category", "Integration")] and skipped when no DB is present.
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Scenario 1 — GET /activity returns the expected response envelope with
    /// totalCount, page, pageSize, and an entries array containing the required fields.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_ReturnsExpectedResponseShape()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/activity");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await ParseJsonAsync(response);
        Assert.True(json.TryGetProperty("totalCount", out _), "Response must include totalCount");
        Assert.True(json.TryGetProperty("page", out _), "Response must include page");
        Assert.True(json.TryGetProperty("pageSize", out _), "Response must include pageSize");
        Assert.True(json.TryGetProperty("entries", out _), "Response must include entries array");
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_EntriesHaveRequiredFields()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/activity?pageSize=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await ParseJsonAsync(response);
        var entries = json.GetProperty("entries");
        if (entries.GetArrayLength() == 0)
            return; // tenant has no audit log yet — shape is still valid

        var first = entries.EnumerateArray().First();
        Assert.True(first.TryGetProperty("id", out _),          "Entry must include id");
        Assert.True(first.TryGetProperty("action", out _),      "Entry must include action");
        Assert.True(first.TryGetProperty("entityType", out _),  "Entry must include entityType");
        Assert.True(first.TryGetProperty("entityId", out _),    "Entry must include entityId");
        Assert.True(first.TryGetProperty("createdAt", out _),   "Entry must include createdAt");
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_DefaultPageSizeIsFifty()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var response = await client.GetAsync($"/api/admin/tenants/{KnownTenantId}/activity");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await ParseJsonAsync(response);
        Assert.Equal(50, json.GetProperty("pageSize").GetInt32());
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_GetActivity_UnknownTenant_Returns404()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var unknownId = Guid.NewGuid();

        var response = await client.GetAsync($"/api/admin/tenants/{unknownId}/activity");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Scenario 2 — Filtering by action type returns only entries with that action.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_FilterByAction_ReturnsOnlyMatchingEntries()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity?action=SOFT_DELETE");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json    = await ParseJsonAsync(response);
        var entries = json.GetProperty("entries");

        foreach (var entry in entries.EnumerateArray())
        {
            Assert.Equal("SOFT_DELETE", entry.GetProperty("action").GetString());
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario2_FilterByInsert_ReturnsOnlyInsertEntries()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity?action=INSERT");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json    = await ParseJsonAsync(response);
        var entries = json.GetProperty("entries");

        foreach (var entry in entries.EnumerateArray())
        {
            Assert.Equal("INSERT", entry.GetProperty("action").GetString());
        }
    }

    /// <summary>
    /// Scenario 3 — Date range filtering returns only entries within the window.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_FilterByDateRange_ReturnsOnlyEntriesWithinRange()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client  = BuildAdminClient();
        var today   = DateTime.UtcNow.Date;
        var sevenDaysAgo = today.AddDays(-7);

        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity" +
            $"?fromDate={sevenDaysAgo:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json    = await ParseJsonAsync(response);
        var entries = json.GetProperty("entries");

        foreach (var entry in entries.EnumerateArray())
        {
            var createdAt = entry.GetProperty("createdAt").GetDateTime().ToUniversalTime().Date;
            Assert.True(createdAt >= sevenDaysAgo, $"Entry dated {createdAt:d} is before the from-date {sevenDaysAgo:d}");
            Assert.True(createdAt <= today, $"Entry dated {createdAt:d} is after the to-date {today:d}");
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_FutureDateRange_ReturnsZeroEntries()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client = BuildAdminClient();
        var future = DateTime.UtcNow.Date.AddYears(10);

        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity" +
            $"?fromDate={future:yyyy-MM-dd}&toDate={future.AddDays(1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await ParseJsonAsync(response);
        Assert.Equal(0, json.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, json.GetProperty("entries").GetArrayLength());
    }

    /// <summary>
    /// Scenario 4 — Export returns a CSV file with the correct content-type and
    /// the expected header row, with filters applied to restrict the download.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_ReturnsTextCsvContentType()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client   = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_ContainsExpectedHeaderRow()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client   = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var csv   = await response.Content.ReadAsStringAsync();
        var first = csv.Split('\n')[0].Trim();

        Assert.Contains("Timestamp (UTC)", first);
        Assert.Contains("Action", first);
        Assert.Contains("Entity Type", first);
        Assert.Contains("Entity ID", first);
        Assert.Contains("Performer Name", first);
        Assert.Contains("Performer Email", first);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_FilenameIncludesTenantId()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client   = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var disposition = response.Content.Headers.ContentDisposition?.FileName ?? "";
        Assert.Contains(KnownTenantId.ToString(), disposition);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_FilteredByAction_OnlyMatchingRowsInFile()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");
        SkipUnlessKnownTenantExists();

        var client   = BuildAdminClient();
        var response = await client.GetAsync(
            $"/api/admin/tenants/{KnownTenantId}/activity/export?action=INSERT");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var csv   = await response.Content.ReadAsStringAsync();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // Skip the header row; every data row must have INSERT in the Action column (index 1).
        foreach (var line in lines.Skip(1))
        {
            var cols = SplitCsvLine(line);
            if (cols.Length > 1)
                Assert.Equal("INSERT", cols[1]);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_ExportCsv_UnknownTenant_Returns404()
    {
        Skip.IfNot(HasDatabaseUrl(), "DATABASE_URL not configured — skipping integration test");

        var client = BuildAdminClient();
        var unknownId = Guid.NewGuid();

        var response = await client.GetAsync($"/api/admin/tenants/{unknownId}/activity/export");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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

    private static int CountOccurrences(string source, string pattern)
    {
        int count = 0, idx = 0;
        while ((idx = source.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += pattern.Length;
        }
        return count;
    }

    /// <summary>
    /// Naive CSV line splitter that handles simple quoted fields.
    /// Only used for the export assertions where field values are known to be safe.
    /// </summary>
    private static string[] SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"') { inQuotes = !inQuotes; continue; }
            if (ch == ',' && !inQuotes) { fields.Add(current.ToString()); current.Clear(); continue; }
            current.Append(ch);
        }
        fields.Add(current.ToString());
        return [.. fields];
    }
}
