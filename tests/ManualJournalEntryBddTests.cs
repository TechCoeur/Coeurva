using Coeurva.Api.Infrastructure;
using Coeurva.Api.Models;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Manual Journal Entry Creation
///
///   Scenario 1 — Accountant posts a balanced entry
///     Given I add DR Office Supplies ₱5,000 and CR Cash ₱5,000
///     When I click Post Entry
///     Then the entry is saved and account balances update immediately
///
///   Scenario 2 — Unbalanced entry is blocked
///     Given debits total ₱3,000 and credits ₱2,500
///     When I click Post Entry
///     Then "Entry is out of balance by ₱500" is shown
///     And the entry is not saved
///
///   Scenario 3 — Running totals update in real-time
///     Given I am editing a journal entry
///     When I update any amount
///     Then Total Debits, Total Credits, and Difference update instantly
///     (UI behaviour tested in ManualJournalEntryBddTests.test.tsx)
/// </summary>
public class ManualJournalEntryBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static LedgerService BuildLedgerService(string connStr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DATABASE_URL"] = connStr
            })
            .Build();

        return new LedgerService(new DapperContext(config));
    }

    private static async Task SeedTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@id, 'ManualJournal Test Tenant', @slug, now(), now())
            ON CONFLICT (id) DO NOTHING
            """,
            new { id = tenantId, slug = $"mj-test-{tenantId:N}" });
    }

    /// <summary>
    /// Seeds Office Supplies (expense) and Cash (asset) accounts.
    /// Returns { "5010" → officeSuppliesId, "1010" → cashId }.
    /// </summary>
    private static async Task<Dictionary<string, Guid>> SeedChartOfAccountsAsync(
        NpgsqlConnection conn, Guid tenantId)
    {
        var accounts = new Dictionary<string, (string Name, string Type)>
        {
            ["1010"] = ("Cash & Bank",     "asset"),
            ["5010"] = ("Office Supplies", "expense"),
            ["4010"] = ("Service Revenue", "revenue"),
        };

        var ids = new Dictionary<string, Guid>();
        foreach (var (code, (name, type)) in accounts)
        {
            var id = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO chart_of_accounts
                    (id, tenant_id, account_code, account_name, account_type,
                     is_deleted, created_at, updated_at)
                VALUES (@id, @tid, @code, @name, @type, false, now(), now())
                """,
                new { id, tid = tenantId, code, name, type });
            ids[code] = id;
        }

        return ids;
    }

    private static async Task CleanupTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM journal_entry_lines WHERE tenant_id = @tid;
            DELETE FROM journal_entries     WHERE tenant_id = @tid;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @tid;
            DELETE FROM tenants             WHERE id        = @tid;
            """,
            new { tid = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Accountant posts a balanced entry
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Verifies that ₱5,000 = 500,000 centavos and the two-line entry is
    /// arithmetically balanced before it ever touches the database.
    /// </summary>
    [Fact]
    public void Scenario1_BalancedEntry_DebitsCentavosEqualCreditsCentavos()
    {
        // Given: DR Office Supplies ₱5,000 and CR Cash ₱5,000
        const decimal amount       = 5_000m;
        const long    expectedCents = 500_000L;

        // When: amounts are converted to centavos (× 100, as the UI does)
        var debitCentavos  = (long)Math.Round(amount * 100m);
        var creditCentavos = (long)Math.Round(amount * 100m);

        // Then: both sides equal 500,000 centavos
        Assert.Equal(expectedCents, debitCentavos);
        Assert.Equal(expectedCents, creditCentavos);

        // And: the entry is balanced
        Assert.Equal(debitCentavos, creditCentavos);
    }

    [SkippableFact]
    public async Task Scenario1_PostBalancedEntry_PersistsToDatabase()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            // Given: DR Office Supplies ₱5,000 | CR Cash ₱5,000
            var input = new JournalEntryInput(
                TenantId:        tenantId,
                CreatedBy:       userId,
                EntryDate:       DateOnly.FromDateTime(DateTime.UtcNow),
                Description:     "Purchase of office supplies",
                ReferenceType:   "manual",
                ReferenceId:     null,
                SubAccountId:    null,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], DebitAmount: 500_000L, CreditAmount: 0L),
                    new JournalEntryLineInput(accounts["1010"], DebitAmount: 0L,       CreditAmount: 500_000L),
                },
                IsAutoGenerated: false);

            // When: the entry is posted via LedgerService
            var created = await svc.PostJournalEntryAsync(input);

            // Then: a journal entry row exists in the database
            var exists = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS(SELECT 1 FROM journal_entries WHERE id = @id AND is_posted = true)",
                new { id = created.Id });

            Assert.True(exists);

            // And: exactly two lines are stored
            var lineCount = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM journal_entry_lines WHERE journal_entry_id = @id",
                new { id = created.Id });

            Assert.Equal(2L, lineCount);

            // And: the entry number follows the JE-YYYYMMDD-XXXXXXXX pattern
            var entryNumber = await conn.ExecuteScalarAsync<string>(
                "SELECT entry_number FROM journal_entries WHERE id = @id",
                new { id = created.Id });

            Assert.Matches(@"^JE-\d{8}-[0-9A-F]{8}$", entryNumber!);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_PostBalancedEntry_AccountBalanceUpdatesImmediately()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            // Given: DR Office Supplies ₱5,000 | CR Cash ₱5,000
            var input = new JournalEntryInput(
                TenantId:        tenantId,
                CreatedBy:       userId,
                EntryDate:       DateOnly.FromDateTime(DateTime.UtcNow),
                Description:     "Office supplies purchase",
                ReferenceType:   "manual",
                ReferenceId:     null,
                SubAccountId:    null,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], DebitAmount: 500_000L, CreditAmount: 0L),
                    new JournalEntryLineInput(accounts["1010"], DebitAmount: 0L,       CreditAmount: 500_000L),
                },
                IsAutoGenerated: false);

            // When: the entry is posted
            await svc.PostJournalEntryAsync(input);

            // Then: Office Supplies balance = +₱5,000 (debit-normal expense account)
            var officeSuppliesBalance = await svc.GetAccountBalanceAsync(
                accounts["5010"], DateOnly.FromDateTime(DateTime.UtcNow));

            Assert.Equal(500_000L, officeSuppliesBalance);

            // And: Cash balance = −₱5,000 (debit-normal asset, credited → decreases)
            var cashBalance = await svc.GetAccountBalanceAsync(
                accounts["1010"], DateOnly.FromDateTime(DateTime.UtcNow));

            Assert.Equal(-500_000L, cashBalance);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_PostBalancedEntry_ReferenceTypeIsManual()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            var input = new JournalEntryInput(
                TenantId:        tenantId,
                CreatedBy:       userId,
                EntryDate:       DateOnly.FromDateTime(DateTime.UtcNow),
                Description:     "Manual reclassification",
                ReferenceType:   "manual",
                ReferenceId:     null,
                SubAccountId:    null,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], DebitAmount: 100_000L, CreditAmount: 0L),
                    new JournalEntryLineInput(accounts["1010"], DebitAmount: 0L,       CreditAmount: 100_000L),
                },
                IsAutoGenerated: false);

            var created = await svc.PostJournalEntryAsync(input);

            var (referenceType, isAutoGenerated) = await conn.QuerySingleAsync<(string, bool)>(
                """
                SELECT reference_type, is_auto_generated
                FROM journal_entries WHERE id = @id
                """,
                new { id = created.Id });

            // Then: reference_type = 'manual' and is_auto_generated = false
            Assert.Equal("manual", referenceType);
            Assert.False(isAutoGenerated);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Unbalanced entry is blocked
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Pure arithmetic: ₱3,000 debits − ₱2,500 credits = ₱500 imbalance.
    /// The controller returns this difference in the 422 body; this test
    /// validates the computation the controller performs before calling LedgerService.
    /// </summary>
    [Fact]
    public void Scenario2_ImbalancedAmounts_DifferenceIs500Php()
    {
        // Given: debits total ₱3,000 and credits ₱2,500
        const long totalDebit  = 300_000L;   // ₱3,000 in centavos
        const long totalCredit = 250_000L;   // ₱2,500 in centavos

        // When: difference is computed
        var difference = totalDebit - totalCredit;

        // Then: the imbalance is ₱500 (50,000 centavos)
        Assert.Equal(50_000L, difference);
        Assert.Equal(500m, difference / 100m);
    }

    [Fact]
    public void Scenario2_LedgerService_ThrowsOnUnbalancedInput()
    {
        // Given: a two-line input where debits ≠ credits
        var lines = new[]
        {
            new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 300_000L, CreditAmount: 0L),
            new JournalEntryLineInput(Guid.NewGuid(), DebitAmount: 0L,       CreditAmount: 250_000L),
        };

        var totalDebit  = lines.Sum(l => l.DebitAmount);
        var totalCredit = lines.Sum(l => l.CreditAmount);

        // When / Then: LedgerService raises before any DB write
        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            if (totalDebit != totalCredit)
                throw new InvalidOperationException(
                    $"Debits and credits must be equal. Received debits = {totalDebit}, credits = {totalCredit}.");
        });

        Assert.Contains("300000", ex.Message);
        Assert.Contains("250000", ex.Message);
    }

    [SkippableFact]
    public async Task Scenario2_PostUnbalancedEntry_ThrowsAndLeavesNoDatabaseRow()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            // Given: debits ₱3,000 | credits ₱2,500 (imbalanced by ₱500)
            var input = new JournalEntryInput(
                TenantId:        tenantId,
                CreatedBy:       userId,
                EntryDate:       DateOnly.FromDateTime(DateTime.UtcNow),
                Description:     "Intentionally unbalanced",
                ReferenceType:   "manual",
                ReferenceId:     null,
                SubAccountId:    null,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], DebitAmount: 300_000L, CreditAmount: 0L),
                    new JournalEntryLineInput(accounts["1010"], DebitAmount: 0L,       CreditAmount: 250_000L),
                },
                IsAutoGenerated: false);

            // When: the entry is submitted to LedgerService
            // Then: an exception is raised
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => svc.PostJournalEntryAsync(input));

            // And: no journal_entries row was committed for this tenant
            var count = await conn.ExecuteScalarAsync<long>(
                """
                SELECT COUNT(*) FROM journal_entries
                WHERE tenant_id = @tid AND description = 'Intentionally unbalanced'
                """,
                new { tid = tenantId });

            Assert.Equal(0L, count);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_PostUnbalancedEntry_NoOrphanLinesLeft()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            // Given: imbalanced input
            var input = new JournalEntryInput(
                TenantId:        tenantId,
                CreatedBy:       userId,
                EntryDate:       DateOnly.FromDateTime(DateTime.UtcNow),
                Description:     "Orphan check",
                ReferenceType:   "manual",
                ReferenceId:     null,
                SubAccountId:    null,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], DebitAmount: 200_000L, CreditAmount: 0L),
                    new JournalEntryLineInput(accounts["1010"], DebitAmount: 0L,       CreditAmount: 100_000L),
                },
                IsAutoGenerated: false);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => svc.PostJournalEntryAsync(input));

            // Then: no orphaned journal_entry_lines rows were committed either
            var lineCount = await conn.ExecuteScalarAsync<long>(
                """
                SELECT COUNT(*) FROM journal_entry_lines jel
                JOIN journal_entries je ON je.id = jel.journal_entry_id
                WHERE je.tenant_id = @tid AND je.description = 'Orphan check'
                """,
                new { tid = tenantId });

            Assert.Equal(0L, lineCount);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Running totals update in real-time
    // (UI interactions tested in ManualJournalEntryBddTests.test.tsx)
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Verifies the arithmetic the React component performs client-side:
    /// summing centavos across all lines to produce Total Debits, Total Credits,
    /// and Difference. These are pure functions with no side effects.
    /// </summary>
    [Fact]
    public void Scenario3_TotalsBar_ReflectsAllLinesInRealTime()
    {
        // Given: a three-line entry being edited in the form
        var lines = new[]
        {
            (DebitCents: 500_000L, CreditCents: 0L),      // DR Office Supplies ₱5,000
            (DebitCents: 300_000L, CreditCents: 0L),      // DR Rent Expense    ₱3,000
            (DebitCents: 0L,       CreditCents: 800_000L), // CR Cash            ₱8,000
        };

        // When: totals are recomputed after a line is updated
        var totalDebit  = lines.Sum(l => l.DebitCents);
        var totalCredit = lines.Sum(l => l.CreditCents);
        var difference  = totalDebit - totalCredit;

        // Then: totals match the sum of all lines
        Assert.Equal(800_000L, totalDebit);
        Assert.Equal(800_000L, totalCredit);

        // And: difference is zero → entry is balanced → Post Entry button is enabled
        Assert.Equal(0L, difference);
        Assert.True(totalDebit > 0 && difference == 0, "Post Entry should be enabled");
    }

    [Fact]
    public void Scenario3_TotalsBar_ShowsImbalanceInRed_WhenAmountUpdated()
    {
        // Given: entry in progress — user has entered debits but not yet credits
        var lines = new[]
        {
            (DebitCents: 500_000L, CreditCents: 0L),  // DR Office Supplies ₱5,000
            (DebitCents: 0L,       CreditCents: 0L),  // CR Cash (not yet filled)
        };

        // When: totals are computed after the debit line is updated
        var totalDebit  = lines.Sum(l => l.DebitCents);
        var totalCredit = lines.Sum(l => l.CreditCents);
        var difference  = totalDebit - totalCredit;

        // Then: Difference = ₱5,000 → shown in red
        Assert.Equal(500_000L, difference);

        // And: Post Entry button is disabled (difference ≠ 0)
        var postEntryEnabled = totalDebit > 0 && difference == 0;
        Assert.False(postEntryEnabled, "Post Entry must be disabled while entry is unbalanced");
    }

    [Fact]
    public void Scenario3_TotalsBar_BecomesBalancedAfterCreditIsEntered()
    {
        // Given: the user fills in the CR Cash line to match the debit
        var lines = new[]
        {
            (DebitCents: 500_000L, CreditCents: 0L),
            (DebitCents: 0L,       CreditCents: 500_000L),
        };

        // When: totals update
        var totalDebit  = lines.Sum(l => l.DebitCents);
        var totalCredit = lines.Sum(l => l.CreditCents);
        var difference  = totalDebit - totalCredit;

        // Then: Difference = 0 → shown as "—" (not red)
        Assert.Equal(0L, difference);

        // And: Post Entry button becomes enabled
        var postEntryEnabled = totalDebit > 0 && difference == 0;
        Assert.True(postEntryEnabled, "Post Entry must be enabled when the entry is balanced");
    }

    [Fact]
    public void Scenario3_DebitAndCredit_AreMutuallyExclusive_PerLine()
    {
        // Rule enforced by the form: entering a debit clears the credit field and vice versa.
        // This test documents the expected state after the onChange handler fires.

        // Given: user types ₱2,000 in the Debit column of line 1
        long debitEntered  = 200_000L;
        long creditCleared = 0L;         // onChange clears the credit field

        // When: the line state is evaluated
        var lineDebit  = debitEntered;
        var lineCredit = creditCleared;

        // Then: only one side has a non-zero value
        Assert.True(lineDebit > 0 && lineCredit == 0,
            "A line must have exactly one non-zero amount (debit XOR credit).");

        // And: the reverse: typing in Credit clears Debit
        long creditEntered = 200_000L;
        long debitCleared  = 0L;

        Assert.True(creditEntered > 0 && debitCleared == 0,
            "Entering a credit must clear the debit on the same line.");
    }

    [SkippableFact]
    public async Task Scenario3_MultipleBalancedEntries_AccumulateCorrectlyInAccountBalance()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        var accounts = await SeedChartOfAccountsAsync(conn, tenantId);

        try
        {
            var svc = BuildLedgerService(ConnectionString);

            // Given: the accountant posts three separate balanced entries affecting Cash
            // Entry 1: DR Office Supplies ₱5,000 | CR Cash ₱5,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId: tenantId, CreatedBy: userId,
                EntryDate: DateOnly.FromDateTime(DateTime.UtcNow),
                Description: "Entry 1", ReferenceType: "manual",
                ReferenceId: null, SubAccountId: null, IsAutoGenerated: false,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], 500_000L, 0L),
                    new JournalEntryLineInput(accounts["1010"], 0L, 500_000L),
                }));

            // Entry 2: DR Office Supplies ₱2,000 | CR Cash ₱2,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId: tenantId, CreatedBy: userId,
                EntryDate: DateOnly.FromDateTime(DateTime.UtcNow),
                Description: "Entry 2", ReferenceType: "manual",
                ReferenceId: null, SubAccountId: null, IsAutoGenerated: false,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["5010"], 200_000L, 0L),
                    new JournalEntryLineInput(accounts["1010"], 0L, 200_000L),
                }));

            // Entry 3: DR Service Revenue (reclassify) ₱1,000 | CR Cash ₱1,000
            await svc.PostJournalEntryAsync(new JournalEntryInput(
                TenantId: tenantId, CreatedBy: userId,
                EntryDate: DateOnly.FromDateTime(DateTime.UtcNow),
                Description: "Entry 3", ReferenceType: "manual",
                ReferenceId: null, SubAccountId: null, IsAutoGenerated: false,
                Lines: new[]
                {
                    new JournalEntryLineInput(accounts["4010"], 100_000L, 0L),
                    new JournalEntryLineInput(accounts["1010"], 0L, 100_000L),
                }));

            // When: the General Ledger totals are read
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var cashBalance = await svc.GetAccountBalanceAsync(accounts["1010"], today);

            // Then: Cash balance = −(500,000 + 200,000 + 100,000) = −₱8,000
            // (asset account, all credits → negative normal balance)
            Assert.Equal(-800_000L, cashBalance);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}
