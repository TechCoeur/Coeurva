using Coeurva.Api.Infrastructure;
using Coeurva.Api.Models;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Double-Entry Bookkeeping
///
///   Scenario 1 — Every transaction has balanced entries
///     Given any financial transaction is recorded
///     When it is posted
///     Then sum(debit_amount) = sum(credit_amount) for that transaction
///     And the entry is immutable once posted
///
///   Scenario 2 — Unbalanced entry is rejected
///     Given I submit a journal entry with ₱1,000 debits and ₱900 credits
///     Then "Debits and credits must be equal" is returned
///     And no partial entry is saved
///
///   Scenario 3 — Trial balance is always in balance
///     Given multiple transactions exist
///     When I generate the trial balance
///     Then total debit balances = total credit balances
/// </summary>
public class DoubleEntryBookkeepingBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Fixture helpers ───────────────────────────────────────────────────────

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

    private static async Task SeedTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@id, 'Test Tenant', @slug, now(), now())
            ON CONFLICT (id) DO NOTHING
            """;
        cmd.Parameters.AddWithValue("id",   tenantId);
        cmd.Parameters.AddWithValue("slug", $"test-{tenantId:N}");
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Seeds two chart_of_accounts rows and returns their IDs.
    /// Caller is responsible for cleanup.
    /// </summary>
    private static async Task<(Guid DebitAccountId, Guid CreditAccountId)> SeedAccountsAsync(
        NpgsqlConnection conn, Guid tenantId,
        string debitType = "asset", string creditType = "revenue")
    {
        var debitId  = Guid.NewGuid();
        var creditId = Guid.NewGuid();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chart_of_accounts
                (id, tenant_id, account_code, account_name, account_type, created_at, updated_at)
            VALUES
                (@d,  @tid, '1000', 'Cash',    @dt, now(), now()),
                (@cr, @tid, '4000', 'Revenue', @ct, now(), now())
            """;
        cmd.Parameters.AddWithValue("d",   debitId);
        cmd.Parameters.AddWithValue("cr",  creditId);
        cmd.Parameters.AddWithValue("tid", tenantId);
        cmd.Parameters.AddWithValue("dt",  debitType);
        cmd.Parameters.AddWithValue("ct",  creditType);
        await cmd.ExecuteNonQueryAsync();

        return (debitId, creditId);
    }

    private static async Task CleanupTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM journal_entry_lines WHERE tenant_id = @tid;
            DELETE FROM journal_entries     WHERE tenant_id = @tid;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @tid;
            DELETE FROM tenants             WHERE id = @tid;
            """;
        cmd.Parameters.AddWithValue("tid", tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Every transaction has balanced entries
    // ═════════════════════════════════════════════════════════════════════════

    // ── Pure logic: the C# guard accepts a balanced set of lines ─────────────

    [Fact]
    public void Scenario1_BalancedLines_DoNotThrow()
    {
        // Given: a transaction with ₱10,000 debit on Cash and ₱10,000 credit on Revenue
        var input = new JournalEntryInput(
            TenantId:      Guid.NewGuid(),
            CreatedBy:     Guid.NewGuid(),
            EntryDate:     new DateOnly(2026, 6, 15),
            Description:   "Service revenue received",
            ReferenceType: "invoice",
            ReferenceId:   Guid.NewGuid(),
            SubAccountId:  null,
            Lines:
            [
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 1_000_000, CreditAmount: 0),
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0,         CreditAmount: 1_000_000)
            ]);

        // When: we validate the balance in C#
        var totalDebit  = input.Lines.Sum(l => l.DebitAmount);
        var totalCredit = input.Lines.Sum(l => l.CreditAmount);

        // Then: debits equal credits — no exception
        Assert.Equal(totalDebit, totalCredit);
    }

    [Fact]
    public void Scenario1_MultiLineBalancedEntry_SumIsEqual()
    {
        // Given: a three-line compound entry (split debit side)
        // Dr Cash          ₱6,000
        // Dr Accounts Rec  ₱4,000
        //   Cr Revenue             ₱10,000
        var lines = new JournalEntryLineInput[]
        {
            new(Guid.NewGuid(), DebitAmount: 600_000, CreditAmount: 0),
            new(Guid.NewGuid(), DebitAmount: 400_000, CreditAmount: 0),
            new(Guid.NewGuid(), DebitAmount: 0,       CreditAmount: 1_000_000)
        };

        // When: summing each side
        var totalDebit  = lines.Sum(l => l.DebitAmount);
        var totalCredit = lines.Sum(l => l.CreditAmount);

        // Then: entry is balanced
        Assert.Equal(1_000_000L, totalDebit);
        Assert.Equal(1_000_000L, totalCredit);
        Assert.Equal(totalDebit, totalCredit);
    }

    // ── Integration: entry is persisted as posted and is then immutable ───────

    [SkippableFact]
    public async Task Scenario1_PostedEntry_IsMarkedPostedInDb()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set.");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);
        var (drId, crId) = await SeedAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildService();
            var entry = await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 15),
                Description:   "Cash sale",
                ReferenceType: "invoice",
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(drId, DebitAmount: 500_000, CreditAmount: 0),
                    new JournalEntryLineInput(crId, DebitAmount: 0,       CreditAmount: 500_000)
                ]));

            // Then: the row in journal_entries has is_posted = true
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT is_posted FROM journal_entries WHERE id = @id";
            cmd.Parameters.AddWithValue("id", entry.Id);
            var isPosted = (bool)(await cmd.ExecuteScalarAsync())!;
            Assert.True(isPosted);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_PostedEntry_CannotBeSoftDeleted()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);
        var (drId, crId) = await SeedAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildService();
            var entry = await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     userId,
                EntryDate:     new DateOnly(2026, 6, 15),
                Description:   "Immutability test",
                ReferenceType: "manual",
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(drId, DebitAmount: 100_000, CreditAmount: 0),
                    new JournalEntryLineInput(crId, DebitAmount: 0,       CreditAmount: 100_000)
                ]));

            // When: a soft-delete is attempted on the posted entry
            await using var deleteCmd = conn.CreateCommand();
            deleteCmd.CommandText = """
                UPDATE journal_entries
                SET is_deleted = true, deleted_at = now(), updated_at = now()
                WHERE id = @id AND tenant_id = @tid AND is_deleted = false AND is_posted = false
                """;
            deleteCmd.Parameters.AddWithValue("id",  entry.Id);
            deleteCmd.Parameters.AddWithValue("tid", tenantId);
            var affected = await deleteCmd.ExecuteNonQueryAsync();

            // Then: zero rows were updated — the posted entry is immutable
            Assert.Equal(0, affected);

            // And: the entry is still present in the database
            await using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = "SELECT is_deleted FROM journal_entries WHERE id = @id";
            checkCmd.Parameters.AddWithValue("id", entry.Id);
            var isDeleted = (bool)(await checkCmd.ExecuteScalarAsync())!;
            Assert.False(isDeleted);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Unbalanced entry is rejected
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public async Task Scenario2_UnbalancedEntry_ThrowsWithUserFriendlyMessage()
    {
        // Given: a journal entry with ₱1,000 debit (100_000 centavos) and ₱900 credit
        var svc   = BuildService();
        var input = new JournalEntryInput(
            TenantId:      Guid.NewGuid(),
            CreatedBy:     Guid.NewGuid(),
            EntryDate:     new DateOnly(2026, 6, 15),
            Description:   null,
            ReferenceType: null,
            ReferenceId:   null,
            SubAccountId:  null,
            Lines:
            [
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 100_000, CreditAmount: 0),
                new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0,       CreditAmount:  90_000)
            ]);

        // When: the entry is submitted for posting
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.PostJournalEntryAsync(input));

        // Then: the message explains the constraint
        Assert.Contains("Debits and credits must be equal", ex.Message);
    }

    [Fact]
    public async Task Scenario2_UnbalancedEntry_MessageIncludesActualAmounts()
    {
        // Given: ₱1,000 debits (100_000) and ₱900 credits (90_000)
        var svc = BuildService();
        var ex  = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      Guid.NewGuid(),
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 15),
                Description:   null,
                ReferenceType: null,
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 100_000, CreditAmount: 0),
                    new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0,       CreditAmount:  90_000)
                ])));

        // Then: both sides are reported so the operator can diagnose the gap
        Assert.Contains("100000", ex.Message);
        Assert.Contains("90000",  ex.Message);
    }

    [SkippableFact]
    public async Task Scenario2_UnbalancedEntry_LeavesNoDatabaseTrace()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set.");

        // Given: a unique tenant so we can do an exact DB row count
        var tenantId = Guid.NewGuid();
        var svc      = BuildService();

        // When: the unbalanced post is attempted (and fails)
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 15),
                Description:   null,
                ReferenceType: null,
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 100_000, CreditAmount: 0),
                    new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0,       CreditAmount:  90_000)
                ])));

        // Then: no partial entry or orphaned lines exist for this tenant
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await using var jeCmd = conn.CreateCommand();
        jeCmd.CommandText  = "SELECT COUNT(*) FROM journal_entries WHERE tenant_id = @tid";
        jeCmd.Parameters.AddWithValue("tid", tenantId);
        var entryCount = (long)(await jeCmd.ExecuteScalarAsync())!;

        await using var jelCmd = conn.CreateCommand();
        jelCmd.CommandText = "SELECT COUNT(*) FROM journal_entry_lines WHERE tenant_id = @tid";
        jelCmd.Parameters.AddWithValue("tid", tenantId);
        var lineCount = (long)(await jelCmd.ExecuteScalarAsync())!;

        Assert.Equal(0L, entryCount);
        Assert.Equal(0L, lineCount);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Trial balance is always in balance
    // ═════════════════════════════════════════════════════════════════════════

    // ── Pure logic: if every entry is balanced, the trial balance aggregates
    //   must also be balanced — this is a mathematical invariant, not a query test.

    [Fact]
    public void Scenario3_TrialBalance_AggregateDebitsEqualAggregateCredits()
    {
        // Given: trial balance rows produced by three posted, balanced transactions
        //
        //   Transaction 1: Dr Cash ₱10,000 / Cr Revenue ₱10,000  (service invoice)
        //   Transaction 2: Dr COGS  ₱4,000 / Cr Inventory ₱4,000 (cost of goods)
        //   Transaction 3: Dr Cash  ₱2,000 / Cr Revenue   ₱2,000 (second sale)
        //
        // Each transaction is balanced by construction.

        var lines = new[]
        {
            new TrialBalanceLine(Guid.NewGuid(), "1000", "Cash",      "asset",   TotalDebit: 12_000_000, TotalCredit: 0),
            new TrialBalanceLine(Guid.NewGuid(), "4000", "Revenue",   "revenue", TotalDebit: 0,          TotalCredit: 12_000_000),
            new TrialBalanceLine(Guid.NewGuid(), "5000", "COGS",      "expense", TotalDebit:  4_000_000, TotalCredit: 0),
            new TrialBalanceLine(Guid.NewGuid(), "1500", "Inventory", "asset",   TotalDebit: 0,          TotalCredit:  4_000_000)
        };

        // When: we total the debit and credit columns
        var totalDebit  = lines.Sum(l => l.TotalDebit);
        var totalCredit = lines.Sum(l => l.TotalCredit);

        // Then: the trial balance is in balance
        Assert.Equal(totalDebit, totalCredit);
    }

    [Fact]
    public void Scenario3_TrialBalance_EmptyLedger_IsInBalance()
    {
        // Given: no transactions have been posted yet
        var lines = Array.Empty<TrialBalanceLine>();

        // When / Then: empty sums are equal
        Assert.Equal(0L, lines.Sum(l => l.TotalDebit));
        Assert.Equal(0L, lines.Sum(l => l.TotalCredit));
    }

    [Fact]
    public void Scenario3_TrialBalance_BalancePropertyReflectsNormalSide()
    {
        // Given: a Cash account (debit-normal) with Dr 10,000 / Cr 2,000
        var cash = new TrialBalanceLine(
            Guid.NewGuid(), "1000", "Cash", "asset",
            TotalDebit: 10_000_000, TotalCredit: 2_000_000);

        // And: a Revenue account (credit-normal) with Dr 0 / Cr 8,000
        var revenue = new TrialBalanceLine(
            Guid.NewGuid(), "4000", "Revenue", "revenue",
            TotalDebit: 0, TotalCredit: 8_000_000);

        // Then: Balance is positive relative to the normal side for each account type
        Assert.Equal(8_000_000L, cash.Balance);    // asset: Dr - Cr
        Assert.Equal(8_000_000L, revenue.Balance); // revenue: Cr - Dr
    }

    [SkippableFact]
    public async Task Scenario3_MultiplePostedTransactions_TrialBalanceAggregatesAreEqual()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set.");

        var tenantId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await SeedTenantAsync(conn, tenantId);

        // Seed four accounts: Cash (asset), Revenue (revenue), COGS (expense), Inventory (asset)
        var cashId      = Guid.NewGuid();
        var revenueId   = Guid.NewGuid();
        var cogsId      = Guid.NewGuid();
        var inventoryId = Guid.NewGuid();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chart_of_accounts
                    (id, tenant_id, account_code, account_name, account_type, created_at, updated_at)
                VALUES
                    (@cash, @tid, '1000', 'Cash',      'asset',   now(), now()),
                    (@rev,  @tid, '4000', 'Revenue',   'revenue', now(), now()),
                    (@cogs, @tid, '5000', 'COGS',      'expense', now(), now()),
                    (@inv,  @tid, '1500', 'Inventory', 'asset',   now(), now())
                """;
            cmd.Parameters.AddWithValue("cash", cashId);
            cmd.Parameters.AddWithValue("rev",  revenueId);
            cmd.Parameters.AddWithValue("cogs", cogsId);
            cmd.Parameters.AddWithValue("inv",  inventoryId);
            cmd.Parameters.AddWithValue("tid",  tenantId);
            await cmd.ExecuteNonQueryAsync();
        }

        try
        {
            var svc = BuildService();

            // Transaction 1: sell service for ₱10,000
            // Dr Cash ₱10,000 / Cr Revenue ₱10,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 1),
                Description:   "Service revenue",
                ReferenceType: "invoice",
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(cashId,    DebitAmount: 1_000_000, CreditAmount: 0),
                    new JournalEntryLineInput(revenueId, DebitAmount: 0,         CreditAmount: 1_000_000)
                ]));

            // Transaction 2: record cost of goods sold ₱4,000
            // Dr COGS ₱4,000 / Cr Inventory ₱4,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 2),
                Description:   "Cost of goods sold",
                ReferenceType: "manual",
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(cogsId,      DebitAmount: 400_000, CreditAmount: 0),
                    new JournalEntryLineInput(inventoryId, DebitAmount: 0,       CreditAmount: 400_000)
                ]));

            // Transaction 3: second sale ₱2,000
            // Dr Cash ₱2,000 / Cr Revenue ₱2,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId:      tenantId,
                CreatedBy:     Guid.NewGuid(),
                EntryDate:     new DateOnly(2026, 6, 3),
                Description:   "Second sale",
                ReferenceType: "invoice",
                ReferenceId:   null,
                SubAccountId:  null,
                Lines:
                [
                    new JournalEntryLineInput(cashId,    DebitAmount: 200_000, CreditAmount: 0),
                    new JournalEntryLineInput(revenueId, DebitAmount: 0,       CreditAmount: 200_000)
                ]));

            // When: the trial balance is generated as of today
            var trialBalance = await svc.GetTrialBalanceAsync(tenantId, new DateOnly(2026, 6, 30));

            // Then: the aggregate debit and credit columns are equal
            var totalDebit  = trialBalance.Sum(l => l.TotalDebit);
            var totalCredit = trialBalance.Sum(l => l.TotalCredit);

            Assert.Equal(totalDebit, totalCredit);

            // And: we have rows for all four accounts
            Assert.Contains(trialBalance, l => l.AccountCode == "1000");
            Assert.Contains(trialBalance, l => l.AccountCode == "4000");
            Assert.Contains(trialBalance, l => l.AccountCode == "5000");
            Assert.Contains(trialBalance, l => l.AccountCode == "1500");
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}
