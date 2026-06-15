using Coeurva.Api.Infrastructure;
using Coeurva.Api.Models;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Unit / integration tests for LedgerService.PostJournalEntryAsync.
///
///   Scenario 1 — Balanced entry: debits == credits → succeeds and returns a JournalEntry
///   Scenario 2 — Unbalanced entry: debits ≠ credits → throws InvalidOperationException (C# guard)
///   Scenario 3 — Empty lines: no lines → throws ArgumentException
///
/// Scenario 1 requires a live database (TEST_DATABASE_URL env var).
/// Scenarios 2 and 3 are pure in-process and never touch the DB.
/// </summary>
public class LedgerServiceTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── helpers ──────────────────────────────────────────────────────────────

    private static LedgerService BuildService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DATABASE_URL"] = ConnectionString ?? "Host=localhost;Database=test"
            })
            .Build();

        return new LedgerService(new DapperContext(config));
    }

    private static JournalEntryInput BalancedInput(
        Guid tenantId, Guid accountDebit, Guid accountCredit, long amount = 10000) =>
        new(
            TenantId:      tenantId,
            CreatedBy:     Guid.NewGuid(),
            EntryDate:     DateOnly.FromDateTime(DateTime.UtcNow),
            Description:   "Test revenue entry",
            ReferenceType: "manual",
            ReferenceId:   null,
            SubAccountId:  null,
            Lines:
            [
                new JournalEntryLineInput(accountDebit,  DebitAmount: amount, CreditAmount: 0),
                new JournalEntryLineInput(accountCredit, DebitAmount: 0,      CreditAmount: amount)
            ]);

    // ── Scenario 1: balanced entry succeeds (requires live DB) ────────────────

    [SkippableFact]
    public async Task Scenario1_BalancedEntry_InsertsAndReturnsJournalEntry()
    {
        Skip.If(ConnectionString is null,
            "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        // Seed a minimal chart_of_accounts row so FK succeeds.
        await using var setupConn = new NpgsqlConnection(ConnectionString);
        await setupConn.OpenAsync();

        // Seed tenant first — chart_of_accounts has a FK on tenants.id.
        await using (var cmd = setupConn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO tenants (id, name, slug, created_at, updated_at)
                VALUES (@tid, 'LedgerService Test Tenant', @slug, now(), now())
                ON CONFLICT (id) DO NOTHING
                """;
            cmd.Parameters.AddWithValue("tid",  tenantId);
            cmd.Parameters.AddWithValue("slug", $"ledger-test-{tenantId:N}");
            await cmd.ExecuteNonQueryAsync();
        }

        var debitAccountId  = Guid.NewGuid();
        var creditAccountId = Guid.NewGuid();

        await using (var cmd = setupConn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chart_of_accounts (id, tenant_id, account_code, account_name, account_type, created_at, updated_at)
                VALUES
                  (@d, @tid, '1000', 'Cash',    'asset',   now(), now()),
                  (@c, @tid, '4000', 'Revenue', 'revenue', now(), now())
                """;
            cmd.Parameters.AddWithValue("d",   debitAccountId);
            cmd.Parameters.AddWithValue("c",   creditAccountId);
            cmd.Parameters.AddWithValue("tid", tenantId);
            await cmd.ExecuteNonQueryAsync();
        }

        try
        {
            var svc   = BuildService();
            var input = BalancedInput(tenantId, debitAccountId, creditAccountId);

            var entry = await svc.PostJournalEntryAsync(input);

            Assert.NotEqual(Guid.Empty, entry.Id);
            Assert.Equal(tenantId, entry.TenantId);
        }
        finally
        {
            // Clean up seeded data.
            await using var cmd = setupConn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM journal_entry_lines WHERE tenant_id = @tid;
                DELETE FROM journal_entries     WHERE tenant_id = @tid;
                DELETE FROM chart_of_accounts   WHERE tenant_id = @tid;
                DELETE FROM tenants             WHERE id        = @tid;
                """;
            cmd.Parameters.AddWithValue("tid", tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    // ── Scenario 2: unbalanced entry throws before hitting the DB ─────────────

    [Fact]
    public async Task Scenario2_UnbalancedEntry_ThrowsInvalidOperationException()
    {
        var svc = BuildService();

        var input = new JournalEntryInput(
            TenantId:      Guid.NewGuid(),
            CreatedBy:     Guid.NewGuid(),
            EntryDate:     DateOnly.FromDateTime(DateTime.UtcNow),
            Description:   null,
            ReferenceType: null,
            ReferenceId:   null,
            SubAccountId:  null,
            Lines:
            [
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 5000, CreditAmount: 0),
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0,    CreditAmount: 3000)
                // debits 5000 ≠ credits 3000
            ]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.PostJournalEntryAsync(input));

        Assert.Contains("Debits and credits must be equal", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5000", ex.Message);
        Assert.Contains("3000", ex.Message);
    }

    // ── Scenario 3: no lines throws ArgumentException ─────────────────────────

    [Fact]
    public async Task Scenario3_EmptyLines_ThrowsArgumentException()
    {
        var svc = BuildService();

        var input = new JournalEntryInput(
            TenantId:      Guid.NewGuid(),
            CreatedBy:     Guid.NewGuid(),
            EntryDate:     DateOnly.FromDateTime(DateTime.UtcNow),
            Description:   null,
            ReferenceType: null,
            ReferenceId:   null,
            SubAccountId:  null,
            Lines:         []);

        await Assert.ThrowsAsync<ArgumentException>(
            () => svc.PostJournalEntryAsync(input));
    }
}
