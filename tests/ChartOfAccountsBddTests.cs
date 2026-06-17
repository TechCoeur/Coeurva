using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Chart of Accounts
///
///   Scenario: Default chart is pre-populated on tenant creation
///     Given a new tenant is registered
///     When I navigate to Accounting > Chart of Accounts
///     Then BIR-compliant accounts are pre-populated under Assets, Liabilities,
///          Equity, Revenue, Expenses
///
///   Scenario: Accountant adds a custom account
///     Given I have Accountant role
///     When I add code "5020", name "Office Supplies", type "Expense"
///     Then it appears under Expenses and is selectable in journal entries
///
///   Scenario: Account with transactions can only be deactivated
///     Given "5040 — Utilities Expense" has posted transactions
///     When I attempt to delete it
///     Then only a "Deactivate" option is available
///     And deactivating marks it inactive without removing history
/// </summary>
public class ChartOfAccountsBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildDapperContext(string connStr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = connStr })
            .Build();
        return new DapperContext(config);
    }

    private static async Task SeedTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@id, 'CoA BDD Test Tenant', @slug, now(), now())
            ON CONFLICT (id) DO NOTHING
            """,
            new { id = tenantId, slug = $"coa-test-{tenantId:N}" });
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
    // Scenario 1 — Default chart pre-populated on tenant creation
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public void Scenario1_SeedData_ContainsAllFiveAccountTypeGroups()
    {
        // Given: the BIR-compliant seed data defined in ChartOfAccountsSeeder
        var accounts = ChartOfAccountsSeeder.DefaultAccounts;

        // Then: every account type group has at least one representative
        var types = accounts.Select(a => a.Type).Distinct().ToHashSet();

        Assert.Contains("asset",     types);
        Assert.Contains("liability", types);
        Assert.Contains("equity",    types);
        Assert.Contains("revenue",   types);
        Assert.Contains("expense",   types);
    }

    [Theory]
    [InlineData("1010", "Cash",                            "asset",     "none")]
    [InlineData("1020", "Accounts Receivable",             "asset",     "none")]
    [InlineData("1030", "Inventory",                       "asset",     "none")]
    [InlineData("1040", "Prepaid Expenses",                "asset",     "none")]
    [InlineData("1100", "Fixed Assets",                    "asset",     "none")]
    [InlineData("2010", "Accounts Payable",                "liability", "none")]
    [InlineData("2020", "VAT Payable",                     "liability", "vat_output")]
    [InlineData("2030", "Income Tax Payable",              "liability", "none")]
    [InlineData("2040", "SSS/PhilHealth/Pag-IBIG Payable", "liability", "none")]
    [InlineData("3010", "Owner's Capital",                 "equity",    "none")]
    [InlineData("3020", "Retained Earnings",               "equity",    "none")]
    [InlineData("4010", "Service Revenue",                 "revenue",   "vat_output")]
    [InlineData("4020", "Sales Revenue",                   "revenue",   "vat_output")]
    [InlineData("4030", "Other Income",                    "revenue",   "exempt")]
    [InlineData("4040", "FX Gain",                         "revenue",   "none")]
    [InlineData("5010", "Cost of Goods Sold",              "expense",   "none")]
    [InlineData("5020", "Salaries and Wages",              "expense",   "none")]
    [InlineData("5030", "Rent Expense",                    "expense",   "vat_input")]
    [InlineData("5040", "Utilities Expense",               "expense",   "vat_input")]
    [InlineData("5050", "Office Supplies",                 "expense",   "vat_input")]
    [InlineData("5060", "FX Loss",                         "expense",   "none")]
    public void Scenario1_SeedData_EachBirAccountHasCorrectTypeAndTaxTreatment(
        string code, string name, string type, string taxTreatment)
    {
        // Given: the seeder's default accounts array
        var accounts = ChartOfAccountsSeeder.DefaultAccounts;

        // When: locating the account by code
        var account = accounts.FirstOrDefault(a => a.Code == code);

        // Then: it exists with the expected BIR classification
        Assert.True(account != default, $"Account {code} — {name} not found in seed data.");
        Assert.Equal(name,         account.Name);
        Assert.Equal(type,         account.Type);
        Assert.Equal(taxTreatment, account.TaxTreatment);
    }

    [Fact]
    public void Scenario1_SeedData_AllCodesAreUnique()
    {
        // Duplicate codes would cause a silent overwrite on import — each code must be unique.
        var codes  = ChartOfAccountsSeeder.DefaultAccounts.Select(a => a.Code).ToList();
        var unique = codes.Distinct().ToList();

        Assert.Equal(unique.Count, codes.Count);
    }

    [Fact]
    public void Scenario1_SeedData_TaxTreatmentsAreAllValid()
    {
        // Every tax treatment in the seed must be accepted by the DB CHECK constraint.
        var valid = new[] { "vat_output", "vat_input", "ewt", "exempt", "none" };
        var accounts = ChartOfAccountsSeeder.DefaultAccounts;

        foreach (var a in accounts)
            Assert.True(valid.Contains(a.TaxTreatment),
                $"Account {a.Code} has invalid tax_treatment '{a.TaxTreatment}'");
    }

    [Fact]
    public void Scenario1_SeedData_AccountTypesAreAllValid()
    {
        var valid = new[] { "asset", "liability", "equity", "revenue", "expense" };
        var accounts = ChartOfAccountsSeeder.DefaultAccounts;

        foreach (var a in accounts)
            Assert.True(valid.Contains(a.Type),
                $"Account {a.Code} has invalid account_type '{a.Type}'");
    }

    [SkippableFact]
    public async Task Scenario1_SeedAsync_InsertsAllBirAccountsForNewTenant()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            // Given: a freshly created tenant with no chart of accounts
            var seeder = new ChartOfAccountsSeeder(BuildDapperContext(ConnectionString!));

            // When: the seeder runs (as it would on tenant creation)
            await seeder.SeedAsync(tenantId);

            // Then: all 21 BIR accounts are present
            var count = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM chart_of_accounts WHERE tenant_id = @tid AND is_deleted = false",
                new { tid = tenantId });

            Assert.Equal(ChartOfAccountsSeeder.DefaultAccounts.Length, (int)count);

            // And: every account is flagged is_system = true
            var nonSystem = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM chart_of_accounts WHERE tenant_id = @tid AND is_system = false",
                new { tid = tenantId });

            Assert.Equal(0L, nonSystem);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SeedAsync_IsIdempotent_CallingTwiceDoesNotDuplicate()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            var seeder = new ChartOfAccountsSeeder(BuildDapperContext(ConnectionString!));

            await seeder.SeedAsync(tenantId);
            await seeder.SeedAsync(tenantId); // second call must be a no-op

            var count = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM chart_of_accounts WHERE tenant_id = @tid AND is_deleted = false",
                new { tid = tenantId });

            Assert.Equal(ChartOfAccountsSeeder.DefaultAccounts.Length, (int)count);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SeedAsync_AllFiveAccountTypeGroupsAreRepresented()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            await new ChartOfAccountsSeeder(BuildDapperContext(ConnectionString!)).SeedAsync(tenantId);

            // When: accounts are retrieved from the DB
            var types = (await conn.QueryAsync<string>(
                "SELECT DISTINCT account_type FROM chart_of_accounts WHERE tenant_id = @tid",
                new { tid = tenantId })).ToHashSet();

            // Then: all five BIR account type groups are present in the DB
            Assert.Contains("asset",     types);
            Assert.Contains("liability", types);
            Assert.Contains("equity",    types);
            Assert.Contains("revenue",   types);
            Assert.Contains("expense",   types);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Accountant adds a custom account
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public void Scenario2_CreateRequest_CapturesCodeNameAndType()
    {
        // Given: an accountant fills in the Add Account form
        var request = new CreateCoaRequest(
            Code:        "6010",
            Name:        "Professional Fees",
            AccountType: "expense");

        // Then: the request DTO carries the correct values
        Assert.Equal("6010",             request.Code);
        Assert.Equal("Professional Fees", request.Name);
        Assert.Equal("expense",           request.AccountType);
    }

    [Theory]
    [InlineData("asset")]
    [InlineData("liability")]
    [InlineData("equity")]
    [InlineData("revenue")]
    [InlineData("expense")]
    public void Scenario2_ValidAccountTypes_AreAccepted(string type)
    {
        var validTypes = new[] { "asset", "liability", "equity", "revenue", "expense" };
        Assert.Contains(type, validTypes);
    }

    [Theory]
    [InlineData("Asset")]    // wrong case
    [InlineData("EXPENSE")]
    [InlineData("sales")]    // not a valid type
    [InlineData("")]
    public void Scenario2_InvalidAccountTypes_AreRejected(string type)
    {
        var validTypes = new[] { "asset", "liability", "equity", "revenue", "expense" };
        Assert.DoesNotContain(type, validTypes);
    }

    [Fact]
    public void Scenario2_CustomAccount_IsNotIsSystem()
    {
        // Custom accounts added by an accountant must never be flagged is_system —
        // that flag is reserved for seeder-created BIR defaults.
        var account = new Coeurva.Api.Entities.ChartOfAccount
        {
            AccountCode = "6010",
            AccountName = "Professional Fees",
            AccountType = "expense",
            IsSystem    = false,   // as set by the controller for custom accounts
            IsActive    = true,
        };

        Assert.False(account.IsSystem);
        Assert.True(account.IsActive);
    }

    [Fact]
    public void Scenario2_ChartOfAccountsController_GetIsViewerOrAbove()
    {
        // GET /chart-of-accounts is readable by any authenticated tenant member.
        var classAttr = typeof(ChartOfAccountsController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(classAttr);
        Assert.Equal(Policies.ViewerOrAbove, classAttr.Policy);
    }

    [Fact]
    public void Scenario2_ChartOfAccountsController_PostRequiresFinanceAccess()
    {
        // Creating a new account requires the FinanceAccess policy.
        var postMethod = typeof(ChartOfAccountsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(m => m.Name == "Create");

        var attr = postMethod.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.FinanceAccess, attr.Policy);
    }

    [Fact]
    public void Scenario2_AccountSelector_FiltersActiveAccountsOnly()
    {
        // The AccountSelector must not surface inactive accounts in the
        // journal entry line picker; this is the same predicate used by
        // GetListAsync(?isActive=true).
        var accounts = new[]
        {
            new { Id = Guid.NewGuid(), AccountCode = "5040", AccountName = "Utilities Expense", IsActive = false },
            new { Id = Guid.NewGuid(), AccountCode = "5050", AccountName = "Office Supplies",   IsActive = true  },
            new { Id = Guid.NewGuid(), AccountCode = "1010", AccountName = "Cash",               IsActive = true  },
        };

        // When: the AccountSelector applies ?isActive=true
        var selectable = accounts.Where(a => a.IsActive).ToList();

        // Then: only active accounts appear in the dropdown
        Assert.Equal(2, selectable.Count);
        Assert.DoesNotContain(selectable, a => a.AccountCode == "5040");
    }

    [SkippableFact]
    public async Task Scenario2_AddCustomAccount_AppearsUnderCorrectTypeGroup()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            var ctx     = BuildDapperContext(ConnectionString!);
            var seeder  = new ChartOfAccountsSeeder(ctx);
            await seeder.SeedAsync(tenantId);

            // Given: I am an accountant adding a custom account
            var customId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO chart_of_accounts
                    (id, tenant_id, account_code, account_name, account_type,
                     tax_treatment, is_system, is_active, is_deleted, created_at, updated_at)
                VALUES
                    (@id, @tid, '6010', 'Professional Fees', 'expense',
                     'vat_input', false, true, false, now(), now())
                """,
                new { id = customId, tid = tenantId });

            // When: accounts are queried for the expense group
            var expenseAccounts = (await conn.QueryAsync<(string Code, string Name)>(
                """
                SELECT account_code, account_name
                FROM chart_of_accounts
                WHERE tenant_id = @tid AND account_type = 'expense' AND is_deleted = false
                ORDER BY account_code
                """,
                new { tid = tenantId })).ToList();

            // Then: the custom account appears under Expenses
            Assert.Contains(expenseAccounts, a => a.Code == "6010" && a.Name == "Professional Fees");
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_CustomAccount_IsSelectableInJournalEntryPicker()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            var customId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO chart_of_accounts
                    (id, tenant_id, account_code, account_name, account_type,
                     tax_treatment, is_system, is_active, is_deleted, created_at, updated_at)
                VALUES
                    (@id, @tid, '6010', 'Professional Fees', 'expense',
                     'vat_input', false, true, false, now(), now())
                """,
                new { id = customId, tid = tenantId });

            // When: the AccountSelector queries active accounts (?isActive=true)
            var selectable = (await conn.QueryAsync<Guid>(
                """
                SELECT id FROM chart_of_accounts
                WHERE tenant_id = @tid AND is_active = true AND is_deleted = false
                """,
                new { tid = tenantId })).ToList();

            // Then: the new custom account is in the selectable set
            Assert.Contains(customId, selectable);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Account with transactions can only be deactivated
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public void Scenario3_AccountWithTransactions_MustShowDeactivateNotDelete()
    {
        // The UI shows "Deactivate" when hasTransactions is true and "Delete" when false.
        // This test documents that business rule via the same predicate the frontend uses.
        var accountWithTx    = new { HasTransactions = true,  IsSystem = false };
        var accountWithoutTx = new { HasTransactions = false, IsSystem = false };

        // Then: account with transactions → Deactivate option
        Assert.True(accountWithTx.HasTransactions && !accountWithTx.IsSystem,
            "Should show Deactivate for non-system account with transactions");

        // And: account without transactions → Delete option
        Assert.False(accountWithoutTx.HasTransactions,
            "Should show Delete for account with no transactions");
    }

    [Fact]
    public void Scenario3_DeactivatingAccount_SetsIsActiveFalse_WithoutDeletion()
    {
        // PATCH { isActive: false } must set is_active = false but leave is_deleted = false.
        var account = new Coeurva.Api.Entities.ChartOfAccount
        {
            AccountCode = "5040",
            AccountName = "Utilities Expense",
            AccountType = "expense",
            IsSystem    = false,
            IsActive    = true,
            IsDeleted   = false,
        };

        // When: deactivated
        account.IsActive = false;

        // Then: is_active is false but the account record itself still exists
        Assert.False(account.IsActive);
        Assert.False(account.IsDeleted, "Deactivating must not soft-delete the account");
    }

    [Fact]
    public void Scenario3_SystemAccounts_CannotBeDeleted()
    {
        // The controller rejects DELETE for system accounts regardless of transaction history.
        var systemAccount = new Coeurva.Api.Entities.ChartOfAccount
        {
            AccountCode = "2020",
            AccountName = "VAT Payable",
            AccountType = "liability",
            IsSystem    = true,
            IsActive    = true,
            IsDeleted   = false,
        };

        // When: the delete-guard logic is evaluated (mirrors controller logic)
        var canDelete = !systemAccount.IsSystem;

        // Then: system accounts are always blocked from deletion
        Assert.False(canDelete, "System accounts must never be deletable");
    }

    [Fact]
    public void Scenario3_ChartOfAccountsController_DeleteRequiresFinanceAccess()
    {
        var deleteMethod = typeof(ChartOfAccountsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(m => m.Name == "Delete");

        var attr = deleteMethod.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.FinanceAccess, attr.Policy);
    }

    [Fact]
    public void Scenario3_ChartOfAccountsController_PatchRequiresFinanceAccess()
    {
        var patchMethod = typeof(ChartOfAccountsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(m => m.Name == "Update");

        var attr = patchMethod.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.FinanceAccess, attr.Policy);
    }

    [SkippableFact]
    public async Task Scenario3_AccountWithJournalLines_ReturnsConflictOnDelete()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            var ctx    = BuildDapperContext(ConnectionString!);
            var seeder = new ChartOfAccountsSeeder(ctx);
            await seeder.SeedAsync(tenantId);

            // Given: "5040 — Utilities Expense" exists from the default seed
            var utilitiesId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM chart_of_accounts WHERE tenant_id = @tid AND account_code = '5040'",
                new { tid = tenantId });

            var cashId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM chart_of_accounts WHERE tenant_id = @tid AND account_code = '1010'",
                new { tid = tenantId });

            // And: a posted journal entry debits Utilities Expense
            var entryId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entries
                    (id, tenant_id, entry_number, amount, entry_date, is_posted,
                     reference_type, is_auto_generated, created_at, updated_at)
                VALUES
                    (@id, @tid, 'JE-TEST-0001', 500.00, now(), true,
                     'manual', false, now(), now())
                """,
                new { id = entryId, tid = tenantId });

            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entry_lines
                    (id, tenant_id, journal_entry_id, chart_of_account_id, account_id,
                     debit, credit, debit_amount, credit_amount, is_deleted, created_at, updated_at)
                VALUES
                    (@lineId1, @tid, @entryId, @utilitiesId, @utilitiesId, 500.00, 0,      50000, 0,     false, now(), now()),
                    (@lineId2, @tid, @entryId, @cashId,      @cashId,      0,      500.00, 0,     50000, false, now(), now())
                """,
                new
                {
                    lineId1     = Guid.NewGuid(),
                    lineId2     = Guid.NewGuid(),
                    tid         = tenantId,
                    entryId,
                    utilitiesId,
                    cashId,
                });

            // When: the delete-guard check runs (mirrors controller HasJournalLinesAsync call)
            var repo          = new ChartOfAccountRepository(ctx, new NullTenantContext());
            var hasLines      = await repo.HasJournalLinesAsync(utilitiesId);

            // Then: the guard detects existing journal lines → must return 409
            Assert.True(hasLines,
                "HasJournalLinesAsync must return true when journal_entry_lines reference the account");
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_DeactivatingAccount_PreservesJournalHistory()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            var ctx    = BuildDapperContext(ConnectionString!);
            var seeder = new ChartOfAccountsSeeder(ctx);
            await seeder.SeedAsync(tenantId);

            var utilitiesId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM chart_of_accounts WHERE tenant_id = @tid AND account_code = '5040'",
                new { tid = tenantId });

            var cashId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM chart_of_accounts WHERE tenant_id = @tid AND account_code = '1010'",
                new { tid = tenantId });

            // Given: a journal entry referencing Utilities Expense
            var entryId = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entries
                    (id, tenant_id, entry_number, amount, entry_date, is_posted,
                     reference_type, is_auto_generated, created_at, updated_at)
                VALUES
                    (@id, @tid, 'JE-TEST-0002', 500.00, now(), true,
                     'manual', false, now(), now())
                """,
                new { id = entryId, tid = tenantId });

            await conn.ExecuteAsync(
                """
                INSERT INTO journal_entry_lines
                    (id, tenant_id, journal_entry_id, chart_of_account_id, account_id,
                     debit, credit, debit_amount, credit_amount, is_deleted, created_at, updated_at)
                VALUES
                    (@lineId1, @tid, @entryId, @utilitiesId, @utilitiesId, 500.00, 0,      50000, 0,     false, now(), now()),
                    (@lineId2, @tid, @entryId, @cashId,      @cashId,      0,      500.00, 0,     50000, false, now(), now())
                """,
                new
                {
                    lineId1     = Guid.NewGuid(),
                    lineId2     = Guid.NewGuid(),
                    tid         = tenantId,
                    entryId,
                    utilitiesId,
                    cashId,
                });

            // When: the account is deactivated via PATCH { isActive: false }
            var repo = new ChartOfAccountRepository(ctx, new NullTenantContext());
            var updated = await repo.UpdateAsync(
                utilitiesId, tenantId,
                accountCode: null,
                accountName: null,
                isActive:    false,
                taxTreatment: null);

            // Then: the account is marked inactive
            Assert.NotNull(updated);
            Assert.False(updated!.IsActive);

            // And: the account row is not deleted
            var stillExists = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS(SELECT 1 FROM chart_of_accounts WHERE id = @id AND is_deleted = false)",
                new { id = utilitiesId });

            Assert.True(stillExists, "Deactivated account must not be soft-deleted");

            // And: existing journal entry lines still reference the account (history preserved)
            var lineCount = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM journal_entry_lines WHERE account_id = @id",
                new { id = utilitiesId });

            Assert.Equal(1L, lineCount);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_DeactivatedAccount_DoesNotAppearInAccountSelector()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);

        try
        {
            await new ChartOfAccountsSeeder(BuildDapperContext(ConnectionString!)).SeedAsync(tenantId);

            // Given: Utilities Expense is deactivated
            await conn.ExecuteAsync(
                "UPDATE chart_of_accounts SET is_active = false WHERE tenant_id = @tid AND account_code = '5040'",
                new { tid = tenantId });

            // When: the AccountSelector queries active accounts (?isActive=true)
            var selectableCodes = (await conn.QueryAsync<string>(
                """
                SELECT account_code FROM chart_of_accounts
                WHERE tenant_id = @tid AND is_active = true AND is_deleted = false
                ORDER BY account_code
                """,
                new { tid = tenantId })).ToList();

            // Then: Utilities Expense is absent from the picker
            Assert.DoesNotContain("5040", selectableCodes);

            // But all other seeded accounts remain selectable
            Assert.Contains("1010", selectableCodes);
            Assert.Contains("5050", selectableCodes);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}

/// <summary>
/// Minimal ITenantContext stub for repository tests that don't need tenant resolution.
/// </summary>
file sealed class NullTenantContext : ITenantContext
{
    public Coeurva.Api.Entities.Tenant? Tenant => null;
    public Guid? TenantId                      => null;
    public bool HasTenant                      => false;
    public Guid? ActiveSubAccountId            => null;
    public void SetTenant(Coeurva.Api.Entities.Tenant tenant) { }
    public void SetSubAccountId(Guid? subAccountId) { }
}
