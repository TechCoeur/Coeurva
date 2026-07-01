using Dapper;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Invoice Number Generation
///
///   Scenario: Invoice number is auto-generated
///     Given my tenant prefix is "INV"
///     When I create a new invoice
///     Then it is assigned INV-2026-0001
///     And the next invoice gets INV-2026-0002
///
///   Scenario: Sequence is per-tenant and race-condition-safe
///     Given Tenant A and Tenant B create their first invoice simultaneously
///     Then both independently receive INV-2026-0001 with no duplicates
///
///   Scenario: Sub-accounts share the parent tenant sequence
///     Given sub-account A creates invoice #5
///     When sub-account B creates the next invoice
///     Then sub-account B gets #6
///
/// These exercise the real `generate_invoice_number` plpgsql function (which
/// locks the per-tenant/year row via SELECT ... FOR UPDATE), so they run only
/// when TEST_DATABASE_URL is set — otherwise they are skipped, same as the
/// other *IntegrationTests/BddTests in this project.
/// </summary>
public class InvoiceNumberGenerationBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static Task<string> GenerateAsync(NpgsqlConnection conn, Guid tenantId) =>
        conn.ExecuteScalarAsync<string>("SELECT generate_invoice_number(@tid)", new { tid = tenantId });

    private static async Task CleanupTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM invoice_sequences WHERE tenant_id = @tid;
            DELETE FROM tenants           WHERE id        = @tid;
            """,
            new { tid = tenantId });
    }

    private static int CurrentYear => DateTime.UtcNow.Year;

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Invoice number is auto-generated
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_FirstInvoice_GetsNumberOne()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        try
        {
            // Given: a tenant with the default "INV" prefix
            // When: the first invoice is created
            var number = await GenerateAsync(conn, tenantId);

            // Then: it is assigned INV-<year>-0001
            Assert.Equal($"INV-{CurrentYear}-0001", number);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SecondInvoice_IncrementsToNumberTwo()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        try
        {
            // Given: the first invoice has already been created
            var first = await GenerateAsync(conn, tenantId);

            // When: a second invoice is created
            var second = await GenerateAsync(conn, tenantId);

            // Then: the sequence advances by one
            Assert.Equal($"INV-{CurrentYear}-0001", first);
            Assert.Equal($"INV-{CurrentYear}-0002", second);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_CustomPrefix_IsUsedInGeneratedNumber()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        try
        {
            // Given: a tenant whose invoice prefix has been changed to "ACME"
            await conn.ExecuteAsync(
                """
                INSERT INTO tenants (id, name, slug, invoice_prefix, created_at, updated_at)
                VALUES (@id, 'Prefix Test Tenant', @slug, 'ACME', now(), now())
                """,
                new { id = tenantId, slug = $"prefix-test-{tenantId:N}" });

            // When: an invoice is created
            var number = await GenerateAsync(conn, tenantId);

            // Then: the custom prefix is used instead of the default
            Assert.Equal($"ACME-{CurrentYear}-0001", number);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Sequence is per-tenant and race-condition-safe
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_TwoTenants_SimultaneousFirstInvoice_BothGetNumberOne()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        // Given: Tenant A and Tenant B create their first invoice simultaneously,
        // each over its own connection (mirrors two concurrent HTTP requests).
        await using var connA = new NpgsqlConnection(ConnectionString);
        await using var connB = new NpgsqlConnection(ConnectionString);
        await connA.OpenAsync();
        await connB.OpenAsync();

        try
        {
            var taskA = GenerateAsync(connA, tenantA);
            var taskB = GenerateAsync(connB, tenantB);
            var results = await Task.WhenAll(taskA, taskB);

            // Then: both independently receive INV-<year>-0001 — no cross-contamination
            Assert.Equal($"INV-{CurrentYear}-0001", results[0]);
            Assert.Equal($"INV-{CurrentYear}-0001", results[1]);
        }
        finally
        {
            await CleanupTenantAsync(connA, tenantA);
            await CleanupTenantAsync(connB, tenantB);
        }
    }

    [SkippableFact]
    public async Task Scenario2_ConcurrentInvoicesForSameTenant_ProduceNoDuplicates()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        // Kept below the Supabase session-pooler's per-client connection cap.
        const int concurrency = 8;

        // Given: many concurrent invoice creations for the same tenant, each
        // racing to increment the same invoice_sequences row.
        await using var setupConn = new NpgsqlConnection(ConnectionString);
        await setupConn.OpenAsync();

        try
        {
            // When: `concurrency` calls to generate_invoice_number race in parallel,
            // each on its own connection so Postgres's row lock (FOR UPDATE) is the
            // only thing serializing them.
            var results = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(async _ =>
            {
                await using var conn = new NpgsqlConnection(ConnectionString);
                await conn.OpenAsync();
                return await GenerateAsync(conn, tenantId);
            }));

            // Then: every generated number is unique and the sequence is exactly 1..N — no gaps, no duplicates
            var numbers = results
                .Select(r => int.Parse(r.Split('-')[^1]))
                .OrderBy(n => n)
                .ToList();

            Assert.Equal(concurrency, results.Distinct().Count());
            Assert.Equal(Enumerable.Range(1, concurrency), numbers);
        }
        finally
        {
            await CleanupTenantAsync(setupConn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Sub-accounts share the parent tenant sequence
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_SubAccounts_ShareParentTenantSequence()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // generate_invoice_number is keyed on tenant_id only — sub-accounts don't
        // have a distinct tenant_id, so invoices created from any sub-account of
        // the same tenant necessarily draw from one shared sequence.
        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        try
        {
            // Given: sub-account A has already created invoices #1-#5
            for (var i = 0; i < 4; i++)
                await GenerateAsync(conn, tenantId);
            var subAccountAInvoiceFive = await GenerateAsync(conn, tenantId);

            // When: sub-account B (same parent tenant) creates the next invoice
            var subAccountBInvoiceSix = await GenerateAsync(conn, tenantId);

            // Then: sub-account A got #5 and sub-account B continues the same sequence at #6
            Assert.Equal($"INV-{CurrentYear}-0005", subAccountAInvoiceFive);
            Assert.Equal($"INV-{CurrentYear}-0006", subAccountBInvoiceSix);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}
