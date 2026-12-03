using System.Security.Claims;
using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Tenant Data Isolation
///
///   Scenario 1 — User cannot read another tenant's invoices
///     Given User A belongs to Tenant A and User B to Tenant B
///     When User A calls GET /api/invoices
///     Then only Tenant A invoices are returned
///
///   Scenario 2 — Supabase RLS blocks cross-tenant queries
///     Given a query runs in User A's JWT context against public.invoices
///     Then RLS auto-filters to Tenant A rows only regardless of query parameters
///
///   Scenario 3 — Sub-account data is isolated between sub-accounts
///     Given Sub-account A and B belong to the same tenant
///     When operating in Sub-account A context
///     Then only Sub-account A records are returned
/// </summary>
public class TenantDataIsolationBddTests
{
    // ── Fixed GUIDs ───────────────────────────────────────────────────────────

    private static readonly Guid TenantAId     = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid TenantBId     = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid UserAId       = Guid.Parse("aaaa0000-0000-0000-0000-000000000010");
    private static readonly Guid UserBId       = Guid.Parse("bbbb0000-0000-0000-0000-000000000020");
    private static readonly Guid SubAccountAId = Guid.Parse("cccc0000-0000-0000-0000-000000000001");
    private static readonly Guid SubAccountBId = Guid.Parse("dddd0000-0000-0000-0000-000000000002");

    // ── Shared stubs ──────────────────────────────────────────────────────────

    /// <summary>
    /// Tenant context stub with a configurable active sub-account so tests
    /// can exercise the sub-account scope-switching path without middleware.
    /// </summary>
    private sealed class StubTenantContext(Guid tenantId, Guid? activeSubAccountId = null) : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = tenantId, Name = "Test", Slug = "test" };
        public Tenant? Tenant             => _tenant;
        public Guid?   TenantId           => tenantId;
        public bool    HasTenant          => true;
        public Guid?   ActiveSubAccountId { get; private set; } = activeSubAccountId;
        public void    SetTenant(Tenant t)    { }
        public void    SetSubAccountId(Guid? id) => ActiveSubAccountId = id;
    }

    /// <summary>
    /// In-memory invoice store that honours tenant_id and sub_account_id
    /// filtering exactly as the real Dapper repository does, letting tests
    /// verify that the controller passes the correct parameters.
    /// </summary>
    private sealed class TenantAwareInvoiceRepository : IInvoiceRepository
    {
        private readonly List<Invoice> _store = [];

        public void Seed(Invoice invoice) => _store.Add(invoice);

        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken ct = default)
        {
            if (invoice.Id == Guid.Empty) invoice.Id = Guid.NewGuid();
            _store.Add(invoice);
            return Task.FromResult(invoice);
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<IEnumerable<Invoice>> GetAllAsync(
            Guid tenantId, bool includeDeleted = false, CancellationToken ct = default)
        {
            var results = _store.Where(i => i.TenantId == tenantId);
            if (!includeDeleted) results = results.Where(i => !i.IsDeleted);
            return Task.FromResult(results);
        }

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency,
            decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes,
            IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    /// <summary>
    /// Invoice repository that also applies sub-account scoping, mirroring the
    /// real InvoiceRepository.GetAllAsync SQL filter.
    /// </summary>
    private sealed class SubAccountAwareInvoiceRepository(ITenantContext tenantContext) : IInvoiceRepository
    {
        private readonly List<Invoice> _store = [];

        public void Seed(Invoice invoice) => _store.Add(invoice);

        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken ct = default)
            => Task.FromResult(invoice);

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<IEnumerable<Invoice>> GetAllAsync(
            Guid tenantId, bool includeDeleted = false, CancellationToken ct = default)
        {
            var results = _store.Where(i => i.TenantId == tenantId && !i.IsDeleted);

            // Mirror: AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)
            if (tenantContext.ActiveSubAccountId.HasValue)
            {
                var activeId = tenantContext.ActiveSubAccountId.Value;
                results = results.Where(i => i.SubAccountId == activeId || i.SubAccountId == null);
            }

            return Task.FromResult(results);
        }

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency,
            decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes,
            IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    private static InvoicesController BuildController(
        IInvoiceRepository repo,
        ITenantContext tenantContext,
        Guid userId)
    {
        var controller = new InvoicesController(repo, new NullAuditService(), tenantContext, null!, null!, null!, null!, null!, null!);
        var identity   = new ClaimsIdentity([new Claim("sub", userId.ToString())], "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static Invoice MakeInvoice(Guid tenantId, string number, Guid? subAccountId = null) => new()
    {
        Id            = Guid.NewGuid(),
        TenantId      = tenantId,
        SubAccountId  = subAccountId,
        InvoiceNumber = number,
        Amount        = 100m,
        IssuedDate    = DateTimeOffset.UtcNow
    };

    // ── NullAuditService ──────────────────────────────────────────────────────

    private sealed class NullAuditService : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken ct = default) => Task.CompletedTask;
        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken ct = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — User cannot read another tenant's invoices
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given User A belongs to Tenant A and User B to Tenant B,
    /// When User A calls GET /api/invoices,
    /// Then only Tenant A invoices are returned.
    /// </summary>
    [Fact]
    public async Task Scenario1_GetAll_ReturnsOnlyOwnTenantInvoices()
    {
        // Given: a shared store with invoices from both tenants
        var repo = new TenantAwareInvoiceRepository();
        repo.Seed(MakeInvoice(TenantAId, "INV-A-001"));
        repo.Seed(MakeInvoice(TenantAId, "INV-A-002"));
        repo.Seed(MakeInvoice(TenantBId, "INV-B-001"));  // Tenant B's invoice — must not appear

        var contextA    = new StubTenantContext(TenantAId);
        var controllerA = BuildController(repo, contextA, UserAId);

        // When: User A calls GET /api/invoices
        var result = await controllerA.GetAll();

        // Then: only Tenant A's two invoices are returned
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();
        Assert.Equal(2, invoices.Count);
        Assert.All(invoices, i => Assert.Equal(TenantAId, i.TenantId));
    }

    [Fact]
    public async Task Scenario1_GetAll_DoesNotLeakTenantBInvoicesToTenantA()
    {
        // Given: Tenant B has invoices
        var repo = new TenantAwareInvoiceRepository();
        repo.Seed(MakeInvoice(TenantBId, "INV-B-001"));
        repo.Seed(MakeInvoice(TenantBId, "INV-B-002"));

        var contextA    = new StubTenantContext(TenantAId);
        var controllerA = BuildController(repo, contextA, UserAId);

        // When: User A calls GET /api/invoices (Tenant A has none)
        var result = await controllerA.GetAll();

        // Then: zero invoices — none from Tenant B leak through
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();
        Assert.Empty(invoices);
    }

    [Fact]
    public async Task Scenario1_GetAll_TenantIdPassedToRepository_MatchesTenantContext()
    {
        // The controller must forward tenantContext.TenantId (not a caller-supplied value)
        // to the repository. Verify by checking the tenantId the repository receives.
        Guid? capturedTenantId = null;

        var repo = new CapturingTenantIdRepository(id => capturedTenantId = id);
        var contextA = new StubTenantContext(TenantAId);
        var controller = BuildController(repo, contextA, UserAId);

        await controller.GetAll();

        Assert.Equal(TenantAId, capturedTenantId);
    }

    /// <summary>Captures the tenantId passed to GetAllAsync for assertion.</summary>
    private sealed class CapturingTenantIdRepository(Action<Guid> onGetAll) : IInvoiceRepository
    {
        public Task<Invoice> InsertAsync(Invoice i, IReadOnlyList<InvoiceLineItem> lines, CancellationToken ct = default)
            => Task.FromResult(i);
        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);
        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);
        public Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken ct = default)
        {
            onGetAll(tenantId);
            return Task.FromResult(Enumerable.Empty<Invoice>());
        }
        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default)
            => Task.FromResult(true);
        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Supabase RLS blocks cross-tenant queries
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a query runs in User A's JWT context against public.invoices,
    /// Then RLS auto-filters to Tenant A rows only regardless of query parameters.
    ///
    /// The Dapper repository enforces tenant_id in every WHERE clause — these
    /// tests verify that SQL filter is present and that the secondary RLS
    /// migration (008) contains the correct policy definitions.
    /// </summary>
    [Fact]
    public void Scenario2_InvoiceRepository_GetAllSql_ContainsTenantIdFilter()
    {
        // The production SQL in InvoiceRepository.GetAllAsync always includes
        // "WHERE tenant_id = @TenantId". Read the source to assert this invariant
        // so it cannot be accidentally removed without a test failure.
        var sourceFile = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "backend", "Repositories", "InvoiceRepository.cs");

        var source = File.ReadAllText(Path.GetFullPath(sourceFile));

        Assert.Contains("WHERE tenant_id = @TenantId", source);
    }

    [Fact]
    public void Scenario2_RlsMigration_ContainsIsTenantMemberPolicy_ForInvoices()
    {
        // Verify the RLS migration script creates a SELECT policy on invoices
        // that uses the is_tenant_member() predicate — the defence-in-depth layer.
        var migrationFile = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "database", "migrations", "008_rls_policies.sql");

        var sql = File.ReadAllText(Path.GetFullPath(migrationFile));

        Assert.Contains("CREATE POLICY invoices_select", sql);
        Assert.Contains("is_tenant_member(tenant_id)", sql);
    }

    [Fact]
    public void Scenario2_RlsMigration_ContainsIsTenantMemberFunction()
    {
        var migrationFile = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "database", "migrations", "008_rls_policies.sql");

        var sql = File.ReadAllText(Path.GetFullPath(migrationFile));

        Assert.Contains("CREATE OR REPLACE FUNCTION public.is_tenant_member", sql);
        Assert.Contains("auth.uid()", sql);
    }

    [Fact]
    public async Task Scenario2_CrossTenantGetById_ReturnsNull()
    {
        // Attempting to fetch a Tenant-B invoice using Tenant-A's context
        // must return null (the repository WHERE id = @Id AND tenant_id = @TenantId
        // produces no match).
        var repo = new TenantAwareInvoiceRepository();
        var tenantBInvoice = MakeInvoice(TenantBId, "INV-B-EVIL");
        repo.Seed(tenantBInvoice);

        // User A context — wrong tenant_id for the seeded invoice
        var result = await repo.GetByIdAsync(tenantBInvoice.Id, TenantAId);

        Assert.Null(result);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Sub-account data is isolated between sub-accounts
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given Sub-account A and B belong to the same tenant,
    /// When operating in Sub-account A context,
    /// Then only Sub-account A records are returned.
    /// </summary>
    [Fact]
    public async Task Scenario3_SubAccountAContext_ReturnsOnlySubAccountAInvoices()
    {
        // Given: both sub-accounts have invoices under the same tenant
        var contextA = new StubTenantContext(TenantAId, SubAccountAId);
        var repo     = new SubAccountAwareInvoiceRepository(contextA);

        repo.Seed(MakeInvoice(TenantAId, "INV-SA-A-001", SubAccountAId));
        repo.Seed(MakeInvoice(TenantAId, "INV-SA-A-002", SubAccountAId));
        repo.Seed(MakeInvoice(TenantAId, "INV-SA-B-001", SubAccountBId));  // Must not appear

        var controller = BuildController(repo, contextA, UserAId);

        // When: GET /api/invoices in Sub-account A context
        var result = await controller.GetAll();

        // Then: only Sub-account A's two invoices are returned
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();
        Assert.Equal(2, invoices.Count);
        Assert.All(invoices, i => Assert.Equal(SubAccountAId, i.SubAccountId));
    }

    [Fact]
    public async Task Scenario3_SubAccountAContext_DoesNotReturnSubAccountBInvoices()
    {
        // Given: Sub-account B has invoices, Sub-account A has none
        var contextA = new StubTenantContext(TenantAId, SubAccountAId);
        var repo     = new SubAccountAwareInvoiceRepository(contextA);

        repo.Seed(MakeInvoice(TenantAId, "INV-SA-B-001", SubAccountBId));
        repo.Seed(MakeInvoice(TenantAId, "INV-SA-B-002", SubAccountBId));

        var controller = BuildController(repo, contextA, UserAId);

        // When: operating in Sub-account A context
        var result = await controller.GetAll();

        // Then: zero invoices — Sub-account B records are invisible
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();
        Assert.Empty(invoices);
    }

    [Fact]
    public async Task Scenario3_SubAccountAContext_IncludesUnassignedSharedInvoices()
    {
        // Unscoped invoices (sub_account_id IS NULL) are shared across sub-accounts
        // and must always be visible regardless of active sub-account context.
        var contextA = new StubTenantContext(TenantAId, SubAccountAId);
        var repo     = new SubAccountAwareInvoiceRepository(contextA);

        repo.Seed(MakeInvoice(TenantAId, "INV-SA-A-001", SubAccountAId)); // scoped to A
        repo.Seed(MakeInvoice(TenantAId, "INV-SHARED-001", null));         // unscoped — shared
        repo.Seed(MakeInvoice(TenantAId, "INV-SA-B-001", SubAccountBId)); // scoped to B — must not appear

        var controller = BuildController(repo, contextA, UserAId);

        var result   = await controller.GetAll();
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Equal(2, invoices.Count);
        Assert.Contains(invoices, i => i.SubAccountId == SubAccountAId);
        Assert.Contains(invoices, i => i.SubAccountId == null);
    }

    [Fact]
    public async Task Scenario3_ParentScope_ReturnsAllSubAccountInvoices()
    {
        // When no sub-account context is active (parent scope), all sub-accounts
        // within the tenant are visible — for consolidated views.
        var parentContext = new StubTenantContext(TenantAId, activeSubAccountId: null);
        var repo          = new SubAccountAwareInvoiceRepository(parentContext);

        repo.Seed(MakeInvoice(TenantAId, "INV-SA-A-001", SubAccountAId));
        repo.Seed(MakeInvoice(TenantAId, "INV-SA-B-001", SubAccountBId));
        repo.Seed(MakeInvoice(TenantAId, "INV-SHARED",   null));

        var controller = BuildController(repo, parentContext, UserAId);

        var result   = await controller.GetAll();
        var ok       = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Equal(3, invoices.Count);
    }
}
