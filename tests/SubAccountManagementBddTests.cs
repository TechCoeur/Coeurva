using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Sub-Account Management
///
///   Scenario 1 — Owner creates a sub-account
///     Given I am logged in as a tenant Owner
///     When I navigate to Settings > Sub-Accounts and create "Makati Branch"
///     Then a new sub-account is created (HTTP 201)
///     And it appears in the sub-account list returned by GET /api/sub-accounts
///     And the record carries the correct tenant_id
///
///   Scenario 2 — Sub-account deletion (soft-delete)
///     Given an existing sub-account "Cebu Office"
///     When DELETE /api/sub-accounts/{id} is called
///     Then is_deleted is set to true on the sub-account
///     And the sub-account no longer appears in GET /api/sub-accounts
///
///   Scenario 3 — User switches to sub-account context
///     Given a sub-account "Cebu Office" with invoices assigned to it
///     When TenantContext.ActiveSubAccountId is set to the Cebu Office ID
///     Then only invoices belonging to "Cebu Office" (or with no sub-account) are returned
///     And invoices belonging to other sub-accounts are excluded
///
///   Scenario 4 — Sub-account data is isolated from siblings
///     Given sub-accounts "Branch A" and "Branch B", each with their own invoices
///     When I am in Branch A context
///     Then Branch B invoices are never returned by GetAllAsync
///     And Branch A invoices are returned
///     And invoices with no sub-account (shared records) are also returned
///
///   Scenario 5 — Parent scope sees all records
///     Given sub-accounts "Branch A" and "Branch B", each with one invoice
///     When ActiveSubAccountId is null (parent scope)
///     Then all invoices across all sub-accounts are returned
///
///   Scenario 6 — SubAccountsController is owner-only
///     Given the SubAccountsController class
///     Then it carries [Authorize(Policy = "OwnerOnly")] at the class level
///     And all individual actions inherit that restriction
///
///   Scenario 7 — Sub-account belongs to correct tenant after creation
///     Given I create a sub-account while authenticated as tenant "acme"
///     Then the sub-account's tenant_id equals the authenticated tenant's id
///     And a sub-account created by a different tenant is never mixed in
/// </summary>
public class SubAccountManagementBddTests
{
    // ── Shared GUIDs ──────────────────────────────────────────────────────────

    private static readonly Guid FixedTenantId  = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid OtherTenantId  = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid BranchAId      = Guid.Parse("cccc0000-0000-0000-0000-000000000003");
    private static readonly Guid BranchBId      = Guid.Parse("dddd0000-0000-0000-0000-000000000004");

    // ── Shared infrastructure ─────────────────────────────────────────────────

    /// <summary>
    /// Minimal ITenantContext with a configurable ActiveSubAccountId so tests
    /// can exercise the sub-account switching path.
    /// </summary>
    private sealed class StubTenantContext(Guid tenantId, Guid? activeSubAccountId = null) : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = tenantId, Name = "Test", Slug = "test" };
        public Tenant? Tenant           => _tenant;
        public Guid?   TenantId         => tenantId;
        public bool    HasTenant        => true;
        public Guid?   ActiveSubAccountId { get; private set; } = activeSubAccountId;
        public void    SetTenant(Tenant tenant) { }
        public void    SetSubAccountId(Guid? id) => ActiveSubAccountId = id;
    }

    /// <summary>
    /// Creates a fresh InMemory AppDbContext with a unique database name so
    /// tests do not share state.
    /// </summary>
    private static AppDbContext BuildDb(string name, ITenantContext tc)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            // Disable model caching so each test gets its own compiled model with
            // its own tenantContext captured in the global query filter lambdas.
            // Without this, EF Core reuses the first model built in the process,
            // causing filter lambdas to close over a stale tenantContext reference.
            .EnableServiceProviderCaching(false)
            .Options;
        return new AppDbContext(options, tc);
    }

    /// <summary>
    /// In-memory invoice repository that mirrors the sub-account filtering
    /// logic of the real InvoiceRepository — returned by GetAllAsync only
    /// when sub_account_id matches or the record has no sub-account.
    /// </summary>
    private sealed class SubAccountAwareInvoiceRepository(ITenantContext tenantContext) : IInvoiceRepository
    {
        private readonly List<Invoice> _store = [];

        public void Seed(Invoice invoice) => _store.Add(invoice);

        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken cancellationToken = default)
        {
            invoice.SubAccountId = tenantContext.ActiveSubAccountId;
            _store.Add(invoice);
            return Task.FromResult(invoice);
        }

        public Task<IEnumerable<Invoice>> GetAllAsync(
            Guid tenantId,
            bool includeDeleted = false,
            CancellationToken cancellationToken = default)
        {
            var query = _store.Where(i => i.TenantId == tenantId);

            if (!includeDeleted)
                query = query.Where(i => !i.IsDeleted);

            // Mirror the real repo: when a sub-account is active, show only
            // records for that sub-account plus unassigned (shared) records.
            if (tenantContext.ActiveSubAccountId.HasValue)
                query = query.Where(i =>
                    i.SubAccountId == tenantContext.ActiveSubAccountId ||
                    i.SubAccountId == null);

            return Task.FromResult<IEnumerable<Invoice>>(query.ToList());
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy,
            CancellationToken cancellationToken = default)
        {
            var inv = _store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId);
            if (inv is not null) { inv.IsDeleted = true; inv.DeletedAt = DateTimeOffset.UtcNow; }
            return Task.CompletedTask;
        }

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken cancellationToken = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private static Invoice MakeInvoice(Guid tenantId, Guid? subAccountId = null) => new()
    {
        Id            = Guid.NewGuid(),
        TenantId      = tenantId,
        SubAccountId  = subAccountId,
        InvoiceNumber = $"INV-{Guid.NewGuid().ToString("N")[..6]}",
        Amount        = 100m,
        IssuedDate    = DateTimeOffset.UtcNow
    };

    // ── Scenario 1: Owner creates a sub-account ───────────────────────────────

    [Fact]
    public async Task Scenario1_Create_Returns201_WithNameAndTenantId()
    {
        // Given: Owner tenant context
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario1_Create_Returns201_WithNameAndTenantId), tc);
        var controller = new SubAccountsController(db, tc);

        // When: POST /api/sub-accounts with name "Makati Branch"
        var result = await controller.Create(new CreateSubAccountRequest("Makati Branch", null), CancellationToken.None);

        // Then: HTTP 201 Created
        var created = Assert.IsType<CreatedAtActionResult>(result);
        var response = Assert.IsType<SubAccountResponse>(created.Value);

        Assert.Equal("Makati Branch", response.Name);
        Assert.NotEqual(Guid.Empty, response.Id);
    }

    [Fact]
    public async Task Scenario1_Created_SubAccount_AppearsInGetAll()
    {
        // Given: Owner creates a sub-account
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario1_Created_SubAccount_AppearsInGetAll), tc);
        var controller = new SubAccountsController(db, tc);
        await controller.Create(new CreateSubAccountRequest("Makati Branch", "Metro Manila"), CancellationToken.None);

        // When: GET /api/sub-accounts is called
        var result = await controller.GetAll(CancellationToken.None);

        // Then: it appears in the list
        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<IEnumerable<SubAccountResponse>>(ok.Value).ToList();

        Assert.Single(list);
        Assert.Equal("Makati Branch", list[0].Name);
        Assert.Equal("Metro Manila", list[0].Description);
    }

    [Fact]
    public async Task Scenario1_Created_SubAccount_CarriesCorrectTenantId()
    {
        // Given: Owner in tenant FixedTenantId creates a sub-account
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario1_Created_SubAccount_CarriesCorrectTenantId), tc);
        var controller = new SubAccountsController(db, tc);
        await controller.Create(new CreateSubAccountRequest("Makati Branch", null), CancellationToken.None);

        // Then: the stored entity has TenantId = FixedTenantId
        var stored = await db.SubAccounts.FirstAsync();
        Assert.Equal(FixedTenantId, stored.TenantId);
    }

    [Fact]
    public async Task Scenario1_Create_EmptyName_ReturnsBadRequest()
    {
        // Given: an Owner
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario1_Create_EmptyName_ReturnsBadRequest), tc);
        var controller = new SubAccountsController(db, tc);

        // When: creating with a blank name
        var result = await controller.Create(new CreateSubAccountRequest("   ", null), CancellationToken.None);

        // Then: HTTP 400
        Assert.IsType<BadRequestObjectResult>(result);
    }

    // ── Scenario 2: Sub-account soft-delete ───────────────────────────────────

    [Fact]
    public async Task Scenario2_Delete_SetsIsDeletedTrue_AndReturns204()
    {
        // Given: a sub-account "Cebu Office" exists
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario2_Delete_SetsIsDeletedTrue_AndReturns204), tc);
        var controller = new SubAccountsController(db, tc);

        var createResult = await controller.Create(
            new CreateSubAccountRequest("Cebu Office", null), CancellationToken.None);
        var created = Assert.IsType<SubAccountResponse>(
            ((CreatedAtActionResult)createResult).Value);

        // When: DELETE /api/sub-accounts/{id}
        var deleteResult = await controller.Delete(created.Id, CancellationToken.None);

        // Then: HTTP 204 and is_deleted is true in the database
        Assert.IsType<NoContentResult>(deleteResult);
        var stored = await db.SubAccounts.IgnoreQueryFilters().FirstAsync(s => s.Id == created.Id);
        Assert.True(stored.IsDeleted);
        Assert.NotNull(stored.DeletedAt);
    }

    [Fact]
    public async Task Scenario2_Deleted_SubAccount_DoesNotAppearInGetAll()
    {
        // Given: sub-account created then deleted
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario2_Deleted_SubAccount_DoesNotAppearInGetAll), tc);
        var controller = new SubAccountsController(db, tc);

        var createResult = await controller.Create(
            new CreateSubAccountRequest("Cebu Office", null), CancellationToken.None);
        var created = Assert.IsType<SubAccountResponse>(
            ((CreatedAtActionResult)createResult).Value);
        await controller.Delete(created.Id, CancellationToken.None);

        // When: GET /api/sub-accounts
        var getResult = await controller.GetAll(CancellationToken.None);

        // Then: empty list — soft-deleted record is excluded
        var ok = Assert.IsType<OkObjectResult>(getResult);
        var list = Assert.IsAssignableFrom<IEnumerable<SubAccountResponse>>(ok.Value).ToList();
        Assert.Empty(list);
    }

    [Fact]
    public async Task Scenario2_Delete_UnknownId_Returns404()
    {
        // Given: tenant with no sub-accounts
        var tc = new StubTenantContext(FixedTenantId);
        await using var db = BuildDb(nameof(Scenario2_Delete_UnknownId_Returns404), tc);
        var controller = new SubAccountsController(db, tc);

        // When: DELETE with a random id
        var result = await controller.Delete(Guid.NewGuid(), CancellationToken.None);

        // Then: 404
        Assert.IsType<NotFoundResult>(result);
    }

    // ── Scenario 3: Switching to sub-account context scopes queries ───────────

    [Fact]
    public async Task Scenario3_ActiveSubAccount_FiltersInvoicesToMatchingSubAccount()
    {
        // Given: "Cebu Office" sub-account with one invoice assigned to it
        var cebuId  = Guid.NewGuid();
        var manilaId = Guid.NewGuid();

        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: cebuId);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: cebuId));   // Cebu
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: manilaId)); // Manila — should be hidden
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: null));     // shared — should appear

        // When: GetAllAsync is called with Cebu context active
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: 2 invoices — the Cebu one and the shared (null) one
        Assert.Equal(2, invoices.Count);
        Assert.All(invoices, i => Assert.True(i.SubAccountId == cebuId || i.SubAccountId == null));
    }

    [Fact]
    public async Task Scenario3_ActiveSubAccount_ExcludesOtherSubAccountInvoices()
    {
        // Given: "Cebu Office" context
        var cebuId   = Guid.NewGuid();
        var manilaId = Guid.NewGuid();

        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: cebuId);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: manilaId));

        // When: GetAllAsync
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: Manila invoice is not returned
        Assert.Empty(invoices);
    }

    // ── Scenario 4: Sibling sub-account isolation ─────────────────────────────

    [Fact]
    public async Task Scenario4_BranchA_Context_NeverReturnsBranchBInvoices()
    {
        // Given: Branch A context with Branch A and Branch B invoices seeded
        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: BranchAId);
        var repo = new SubAccountAwareInvoiceRepository(tc);

        var branchAInvoice = MakeInvoice(FixedTenantId, subAccountId: BranchAId);
        var branchBInvoice = MakeInvoice(FixedTenantId, subAccountId: BranchBId);
        repo.Seed(branchAInvoice);
        repo.Seed(branchBInvoice);

        // When: GetAllAsync in Branch A context
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: Branch B invoice is never returned
        Assert.DoesNotContain(invoices, i => i.SubAccountId == BranchBId);
    }

    [Fact]
    public async Task Scenario4_BranchA_Context_ReturnsBranchAAndSharedInvoices()
    {
        // Given: Branch A context with one branch-A, one branch-B, and one shared invoice
        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: BranchAId);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchAId));
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchBId));
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: null));

        // When
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: exactly 2 — Branch A + shared
        Assert.Equal(2, invoices.Count);
        Assert.Contains(invoices, i => i.SubAccountId == BranchAId);
        Assert.Contains(invoices, i => i.SubAccountId == null);
    }

    [Fact]
    public async Task Scenario4_BranchB_Context_NeverReturnsBranchAInvoices()
    {
        // Inverse: when in Branch B, Branch A data is not returned
        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: BranchBId);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchAId));
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchBId));

        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        Assert.DoesNotContain(invoices, i => i.SubAccountId == BranchAId);
        Assert.Single(invoices);
        Assert.Equal(BranchBId, invoices[0].SubAccountId);
    }

    // ── Scenario 5: Parent scope returns all records ──────────────────────────

    [Fact]
    public async Task Scenario5_ParentScope_ReturnsAllSubAccountInvoices()
    {
        // Given: parent scope (null ActiveSubAccountId)
        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: null);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchAId));
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: BranchBId));
        repo.Seed(MakeInvoice(FixedTenantId, subAccountId: null));

        // When: GetAllAsync with no active sub-account
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: all 3 invoices returned — no sub-account filter applied
        Assert.Equal(3, invoices.Count);
    }

    [Fact]
    public async Task Scenario5_ParentScope_TenantIsolation_OtherTenantNeverVisible()
    {
        // Given: parent scope for FixedTenantId with a second tenant's invoice in the store
        var tc = new StubTenantContext(FixedTenantId, activeSubAccountId: null);
        var repo = new SubAccountAwareInvoiceRepository(tc);
        repo.Seed(MakeInvoice(FixedTenantId));
        repo.Seed(MakeInvoice(OtherTenantId)); // different tenant

        // When
        var invoices = (await repo.GetAllAsync(FixedTenantId)).ToList();

        // Then: only the FixedTenantId invoice returned
        Assert.Single(invoices);
        Assert.Equal(FixedTenantId, invoices[0].TenantId);
    }

    // ── Scenario 6: SubAccountsController is owner-only ──────────────────────

    [Fact]
    public void Scenario6_SubAccountsController_ClassLevel_HasOwnerOnlyPolicy()
    {
        // Given: the SubAccountsController registered in the API
        // Then: class-level [Authorize(Policy = "OwnerOnly")] is present
        var attr = typeof(SubAccountsController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    [Fact]
    public void Scenario6_SubAccountsController_NoAction_DowngradesFromOwnerOnly()
    {
        // Then: no individual action carries a weaker policy than OwnerOnly
        var weakerPolicies = new HashSet<string?>
        {
            Policies.AccountantOrAbove,
            Policies.StaffOrAbove,
            Policies.ViewerOrAbove
        };

        var violations = typeof(SubAccountsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Select(m => m.GetCustomAttribute<AuthorizeAttribute>())
            .Where(a => a is not null && weakerPolicies.Contains(a.Policy))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "A SubAccountsController action carries a weaker policy than OwnerOnly.");
    }

    // ── Scenario 7: Tenant isolation on sub-account creation ─────────────────

    [Fact]
    public async Task Scenario7_SubAccount_TenantId_MatchesAuthenticatedTenant()
    {
        // Given: two tenants each with their own controller
        var tcA = new StubTenantContext(FixedTenantId);
        var tcB = new StubTenantContext(OtherTenantId);

        await using var dbA = BuildDb(nameof(Scenario7_SubAccount_TenantId_MatchesAuthenticatedTenant) + "A", tcA);
        await using var dbB = BuildDb(nameof(Scenario7_SubAccount_TenantId_MatchesAuthenticatedTenant) + "B", tcB);

        var controllerA = new SubAccountsController(dbA, tcA);
        var controllerB = new SubAccountsController(dbB, tcB);

        // When: each creates a sub-account
        await controllerA.Create(new CreateSubAccountRequest("Alpha HQ", null), CancellationToken.None);
        await controllerB.Create(new CreateSubAccountRequest("Beta HQ", null), CancellationToken.None);

        // Then: Tenant A's sub-account belongs only to Tenant A
        var subA = await dbA.SubAccounts.FirstAsync();
        Assert.Equal(FixedTenantId, subA.TenantId);

        // And: Tenant B's sub-account belongs only to Tenant B
        var subB = await dbB.SubAccounts.FirstAsync();
        Assert.Equal(OtherTenantId, subB.TenantId);
    }

    [Fact]
    public async Task Scenario7_GetAll_NeverReturnsCrossTenantsSubAccounts()
    {
        // Given: two tenants whose sub-accounts live in separate InMemory databases
        var tcA = new StubTenantContext(FixedTenantId);
        var tcB = new StubTenantContext(OtherTenantId);

        await using var dbA = BuildDb(nameof(Scenario7_GetAll_NeverReturnsCrossTenantsSubAccounts) + "A", tcA);
        await using var dbB = BuildDb(nameof(Scenario7_GetAll_NeverReturnsCrossTenantsSubAccounts) + "B", tcB);

        var controllerA = new SubAccountsController(dbA, tcA);
        var controllerB = new SubAccountsController(dbB, tcB);
        await controllerA.Create(new CreateSubAccountRequest("Tenant A Branch", null), CancellationToken.None);
        await controllerB.Create(new CreateSubAccountRequest("Tenant B Branch", null), CancellationToken.None);

        // When: Tenant A calls GET /api/sub-accounts
        var result = await controllerA.GetAll(CancellationToken.None);

        // Then: only Tenant A's sub-account is returned
        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<IEnumerable<SubAccountResponse>>(ok.Value).ToList();

        Assert.Single(list);
        Assert.Equal("Tenant A Branch", list[0].Name);
    }

    // ── Source-level contract checks ──────────────────────────────────────────

    private static readonly string RepositoriesDir = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "Repositories"));

    [Fact]
    public void SubAccountFilter_IsPresent_InAllRepositoryGetAllMethods()
    {
        // Given: all repository source files in the Repositories directory
        Assert.True(Directory.Exists(RepositoriesDir),
            $"Repositories directory not found at {RepositoriesDir}");

        var financialRepos = new[]
        {
            "InvoiceRepository.cs",
            "JournalEntryRepository.cs",
            "PaymentRepository.cs",
            "ChartOfAccountRepository.cs",
            "ExpenseRecordRepository.cs",
        };

        var missing = financialRepos
            .Where(f =>
            {
                var path = Path.Combine(RepositoriesDir, f);
                if (!File.Exists(path)) return true;
                var src = File.ReadAllText(path);
                // Each file must reference the sub-account filter pattern
                return !src.Contains("sub_account_id", StringComparison.OrdinalIgnoreCase)
                    || !src.Contains("ActiveSubAccountId", StringComparison.Ordinal);
            })
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"These repositories are missing sub_account_id filtering: {string.Join(", ", missing)}");
    }
}
