using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Chain Integrity Verification
///
///   Scenario 1 — Running chain verification for invoices
///     Given the admin is on the Chain Verify tab of a tenant profile
///     When they select "Invoices" and click "Run Verification"
///     Then the API walks every invoice in sequence for that tenant
///     And returns total checked, verified count, and broken count
///
///   Scenario 2 — All records verified clean
///     Given a tenant's invoices have no tampered records
///     When verification completes
///     Then each record shows a green check and its truncated chain hash
///     And the summary shows "X records verified — chain intact"
///
///   Scenario 3 — Tampered record detected
///     Given invoice INV-0043 was modified directly in the database
///     When verification runs
///     Then INV-0043 shows a red cross with "hash mismatch — record may have been modified"
///     And all downstream records show "chain broken from #43"
///     And the summary shows "broken records — tampering detected"
///
///   Scenario 4 — Journal entries can also be verified
///     Given the admin selects "Journal Entries" from the entity dropdown
///     When they run verification
///     Then the chain walk runs on the journal_entries sequence
/// </summary>
public class ChainIntegrityVerificationBddTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private static readonly ChainHashService HashSvc = new(null!);

    public ChainIntegrityVerificationBddTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string? ConnectionString =>
        Environment.GetEnvironmentVariable("DATABASE_URL");

    private static bool HasDatabase() => !string.IsNullOrWhiteSpace(ConnectionString);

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

    private static async Task SeedTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@id, 'Chain Verify Test Tenant', @slug, now(), now())
            ON CONFLICT (id) DO NOTHING
            """,
            new { id = tenantId, slug = $"chain-verify-test-{tenantId:N}" });
    }

    /// <summary>
    /// Seeds a clean, correctly-linked chain of invoices for the tenant.
    /// Returns the seeded invoice ids in sequence order.
    /// </summary>
    private static async Task<List<Guid>> SeedInvoiceChainAsync(
        NpgsqlConnection conn, Guid tenantId, int count)
    {
        var ids = new List<Guid>();
        var previous = ChainHashService.Genesis;
        var now = DateTimeOffset.UtcNow;

        for (var i = 1; i <= count; i++)
        {
            var id = Guid.NewGuid();
            var number = $"INV-{i:D4}";
            var amount = 1000m * i;
            var date = now.AddSeconds(i);
            var hash = HashSvc.ComputeHash(id.ToString(), number, amount, date, previous);

            await conn.ExecuteAsync(
                """
                INSERT INTO invoices
                    (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                     discount_amount, fx_rate, status, issued_date, outstanding_balance,
                     currency, chain_hash, is_deleted, created_at, updated_at)
                VALUES
                    (@id, @tid, @number, @amount, @amount, 0, 0,
                     0, 1, 'draft', @date, @amount,
                     'PHP', @hash, false, @date, @date)
                """,
                new { id, tid = tenantId, number, amount, date = date.UtcDateTime, hash });

            ids.Add(id);
            previous = hash;
        }

        return ids;
    }

    /// <summary>
    /// Seeds a clean, correctly-linked chain of journal entries for the tenant.
    /// </summary>
    private static async Task<List<Guid>> SeedJournalEntryChainAsync(
        NpgsqlConnection conn, Guid tenantId, int count)
    {
        var ids = new List<Guid>();
        var previous = ChainHashService.Genesis;
        var now = DateTimeOffset.UtcNow;

        for (var i = 1; i <= count; i++)
        {
            var id = Guid.NewGuid();
            var number = $"JE-{i:D4}";
            var amount = 500m * i;
            var date = now.AddSeconds(i);
            var hash = HashSvc.ComputeHash(id.ToString(), number, amount, date, previous);

            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entries
                    (id, tenant_id, entry_number, amount, entry_date, is_posted,
                     reference_type, is_auto_generated, chain_hash, created_at, updated_at)
                VALUES
                    (@id, @tid, @number, @amount, @date, true,
                     'manual', false, @hash, @date, @date)
                """,
                new { id, tid = tenantId, number, amount, date = date.UtcDateTime, hash });

            ids.Add(id);
            previous = hash;
        }

        return ids;
    }

    private static async Task CleanupTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM journal_entries WHERE tenant_id = @tid;
            DELETE FROM invoices        WHERE tenant_id = @tid;
            DELETE FROM tenants         WHERE id = @tid;
            """,
            new { tid = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 & 2 — Running verification for invoices; all clean
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1And2_CleanInvoiceChain_ReturnsAllVerifiedNoneBroken()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);

        try
        {
            await SeedInvoiceChainAsync(conn, tenantId, 5);

            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/verify-chain?entity=Invoice");
            var json = await response.Content.ReadAsStringAsync();
            var root = JsonDocument.Parse(json).RootElement;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Invoice", root.GetProperty("entity").GetString());
            Assert.Equal(5, root.GetProperty("total").GetInt32());
            Assert.Equal(5, root.GetProperty("verified").GetInt32());
            Assert.Equal(0, root.GetProperty("broken").GetInt32());

            // Every record has status "ok" and a non-empty storedHash (truncatable in the UI)
            var results = root.GetProperty("results").EnumerateArray().ToList();
            Assert.Equal(5, results.Count);
            Assert.All(results, r =>
            {
                Assert.Equal("ok", r.GetProperty("status").GetString());
                Assert.False(string.IsNullOrEmpty(r.GetProperty("storedHash").GetString()));
            });
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Tampered record detected
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_TamperedRecord_MarksItBrokenAndDownstreamRecordsUnknown()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);

        try
        {
            var ids = await SeedInvoiceChainAsync(conn, tenantId, 4);

            // Given: invoice #2 (INV-0002) was modified directly in the database —
            // its amount is changed after the fact, so the stored hash no longer matches.
            await conn.ExecuteAsync(
                "UPDATE invoices SET amount = amount + 1 WHERE id = @id",
                new { id = ids[1] });

            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/verify-chain?entity=Invoice");
            var json = await response.Content.ReadAsStringAsync();
            var root = JsonDocument.Parse(json).RootElement;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(4, root.GetProperty("total").GetInt32());
            Assert.Equal(1, root.GetProperty("verified").GetInt32()); // only position 1 verifies
            Assert.Equal(3, root.GetProperty("broken").GetInt32());  // positions 2, 3, 4 all counted broken
            Assert.Equal(2, root.GetProperty("firstBrokenAt").GetInt32());

            var results = root.GetProperty("results").EnumerateArray().ToList();

            // Position 1 — untouched, verifies clean
            Assert.Equal("ok", results[0].GetProperty("status").GetString());

            // Position 2 (INV-0002) — the tampered record itself
            Assert.Equal("INV-0002", results[1].GetProperty("sequenceNumber").GetString());
            Assert.Equal("broken", results[1].GetProperty("status").GetString());

            // Positions 3 & 4 — downstream of the break, unverifiable
            Assert.Equal("downstream_broken", results[2].GetProperty("status").GetString());
            Assert.Equal("downstream_broken", results[3].GetProperty("status").GetString());
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 4 — Journal entries can also be verified
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario4_JournalEntryEntity_WalksJournalEntriesSequence()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);

        try
        {
            await SeedJournalEntryChainAsync(conn, tenantId, 3);

            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/verify-chain?entity=JournalEntry");
            var json = await response.Content.ReadAsStringAsync();
            var root = JsonDocument.Parse(json).RootElement;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("JournalEntry", root.GetProperty("entity").GetString());
            Assert.Equal(3, root.GetProperty("total").GetInt32());
            Assert.Equal(3, root.GetProperty("verified").GetInt32());
            Assert.Equal(0, root.GetProperty("broken").GetInt32());

            var results = root.GetProperty("results").EnumerateArray().ToList();
            Assert.Equal("JE-0001", results[0].GetProperty("sequenceNumber").GetString());
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    /// <summary>
    /// Given a tenant with no invoices,
    /// When GET /verify-chain is called,
    /// Then it returns an empty result set with total=0, verified=0, broken=0.
    /// </summary>
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_EmptyTenant_ReturnsZeroedResult()
    {
        Skip.IfNot(HasDatabase(), "DATABASE_URL not configured — skipping integration test");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);

        try
        {
            var client = BuildAdminClient();
            var response = await client.GetAsync($"/api/admin/tenants/{tenantId}/verify-chain?entity=Invoice");
            var json = await response.Content.ReadAsStringAsync();
            var root = JsonDocument.Parse(json).RootElement;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(0, root.GetProperty("total").GetInt32());
            Assert.Equal(0, root.GetProperty("verified").GetInt32());
            Assert.Equal(0, root.GetProperty("broken").GetInt32());
            Assert.Empty(root.GetProperty("results").EnumerateArray());
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}
