using System.Security.Claims;
using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Tests;

/// <summary>
/// BDD scenarios for the Soft-Delete Enforcement feature.
///
///   Scenario 1 — Deleting an invoice via the API
///     Given an existing invoice record
///     When DELETE /invoices/{id} is called
///     Then the invoice's is_deleted flag is set to true
///     And the invoice record remains in the database
///     And an audit log entry is written with action='SOFT_DELETE'
///
///   Scenario 2 — Soft-deleted records excluded from default queries
///     Given a tenant has 5 invoices, 1 of which is soft-deleted
///     When GET /invoices is called
///     Then only 4 invoices are returned
///     And the soft-deleted invoice is not included unless ?includeDeleted=true
///
///   Scenario 3 — No hard-delete endpoint exists
///     Given the API route table
///     When it is scanned for any DELETE handler that executes a SQL DELETE statement
///     Then no such handler exists
/// </summary>
public class SoftDeleteEnforcementBddTests
{
    // ── Shared test infrastructure ────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid FixedUserId   = Guid.Parse("22222222-0000-0000-0000-000000000002");

    private sealed class StubTenantContext : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = FixedTenantId, Name = "Test", Slug = "test" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => _tenant.Id;
        public bool HasTenant => true;
        public void SetTenant(Tenant tenant) { }
        public Guid? ActiveSubAccountId => null;
        public void SetSubAccountId(Guid? subAccountId) { }
    }

    /// <summary>
    /// Sets up the controller with a ClaimsPrincipal so that
    /// User.FindFirstValue("sub") returns the given userId.
    /// </summary>
    private static void AuthorizeController(ControllerBase controller, Guid userId)
    {
        var claims = new[] { new Claim("sub", userId.ToString()) };
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
    }

    // ── Scenario 1: Deleting an invoice via the API ───────────────────────────

    /// <summary>
    /// Capturing stub: records every SoftDeleteAsync call so tests can assert on it.
    /// </summary>
    private sealed class CapturingInvoiceRepository : IInvoiceRepository
    {
        public List<(Guid Id, Guid TenantId, Guid DeletedBy)> SoftDeleteCalls { get; } = [];
        private readonly List<Invoice> _store = [];

        public void Seed(Invoice invoice) => _store.Add(invoice);

        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken cancellationToken = default)
        {
            _store.Add(invoice);
            return Task.FromResult(invoice);
        }

        public Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
        {
            IEnumerable<Invoice> result = includeDeleted
                ? _store.Where(i => i.TenantId == tenantId)
                : _store.Where(i => i.TenantId == tenantId && !i.IsDeleted);

            return Task.FromResult(result);
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId));

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
        {
            SoftDeleteCalls.Add((id, tenantId, deletedBy));

            var invoice = _store.FirstOrDefault(i => i.Id == id && i.TenantId == tenantId);
            if (invoice is not null)
            {
                invoice.IsDeleted = true;
                invoice.DeletedAt = DateTimeOffset.UtcNow;
            }

            return Task.CompletedTask;
        }

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken cancellationToken = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private sealed class NoopAuditService : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    [Fact]
    public async Task Scenario1_DeleteInvoice_CallsSoftDeleteAsync_WithCorrectArguments()
    {
        // Given: a tenant has an existing invoice record
        var invoiceId = Guid.NewGuid();
        var repo = new CapturingInvoiceRepository();
        repo.Seed(new Invoice
        {
            Id = invoiceId,
            TenantId = FixedTenantId,
            InvoiceNumber = "INV-0001",
            Amount = 1000m,
            IssuedDate = DateTimeOffset.UtcNow,
            IsDeleted = false
        });

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: DELETE /invoices/{id} is called
        var result = await controller.SoftDelete(invoiceId);

        // Then: SoftDeleteAsync was called exactly once with the correct tenant and user
        Assert.Single(repo.SoftDeleteCalls);
        var call = repo.SoftDeleteCalls[0];
        Assert.Equal(invoiceId,    call.Id);
        Assert.Equal(FixedTenantId, call.TenantId);
        Assert.Equal(FixedUserId,   call.DeletedBy);
    }

    [Fact]
    public async Task Scenario1_DeleteInvoice_Returns204NoContent()
    {
        // Given: a valid invoice in the tenant's store
        var invoiceId = Guid.NewGuid();
        var repo = new CapturingInvoiceRepository();
        repo.Seed(new Invoice
        {
            Id = invoiceId,
            TenantId = FixedTenantId,
            InvoiceNumber = "INV-0002",
            Amount = 500m,
            IssuedDate = DateTimeOffset.UtcNow
        });

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: DELETE /invoices/{id} is called
        var result = await controller.SoftDelete(invoiceId);

        // Then: HTTP 204 No Content is returned
        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Scenario1_IsDeleted_SetToTrue_RecordRemainsInStore()
    {
        // Given: an invoice that exists in the repository
        var invoiceId = Guid.NewGuid();
        var repo = new CapturingInvoiceRepository();
        var invoice = new Invoice
        {
            Id = invoiceId,
            TenantId = FixedTenantId,
            InvoiceNumber = "INV-0003",
            Amount = 750m,
            IssuedDate = DateTimeOffset.UtcNow,
            IsDeleted = false
        };
        repo.Seed(invoice);

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: the soft-delete is executed
        await controller.SoftDelete(invoiceId);

        // Then: the invoice's is_deleted flag is set to true
        Assert.True(invoice.IsDeleted);

        // And: the record is still present in the store (not physically removed)
        var allIncludingDeleted = (await repo.GetAllAsync(FixedTenantId, includeDeleted: true)).ToList();
        Assert.Single(allIncludingDeleted);
        Assert.Equal(invoiceId, allIncludingDeleted[0].Id);
    }

    [Fact]
    public async Task Scenario1_DeletedAt_PopulatedAfterSoftDelete()
    {
        // Given: an invoice with no DeletedAt
        var invoiceId = Guid.NewGuid();
        var repo = new CapturingInvoiceRepository();
        var invoice = new Invoice
        {
            Id = invoiceId,
            TenantId = FixedTenantId,
            InvoiceNumber = "INV-0004",
            Amount = 200m,
            IssuedDate = DateTimeOffset.UtcNow,
            DeletedAt = null
        };
        repo.Seed(invoice);

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        var before = DateTimeOffset.UtcNow;

        // When: the delete is executed
        await controller.SoftDelete(invoiceId);

        // Then: DeletedAt is now populated and within the expected window
        Assert.NotNull(invoice.DeletedAt);
        Assert.True(invoice.DeletedAt >= before);
        Assert.True(invoice.DeletedAt <= DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public void Scenario1_AuditLog_IsWrittenByAuditService_NotRepository()
    {
        // Audit logging was moved from InvoiceRepository (direct SQL INSERT) to
        // InvoicesController via IAuditService.LogAsync.  Verify the repository
        // no longer contains the old direct audit INSERT pattern.
        var repoFile = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "Repositories", "InvoiceRepository.cs"));

        Assert.True(File.Exists(repoFile), $"InvoiceRepository.cs not found at {repoFile}");

        var source = File.ReadAllText(repoFile);

        // The repository must not embed a raw audit INSERT — that belongs to IAuditService.
        Assert.DoesNotContain("INSERT INTO audit_logs", source, StringComparison.Ordinal);
    }

    // ── Scenario 2: Soft-deleted records excluded from default queries ─────────

    [Fact]
    public async Task Scenario2_GetInvoices_Default_ExcludesSoftDeletedRecord()
    {
        // Given: a tenant has 5 invoices, 1 of which is soft-deleted
        var repo = new CapturingInvoiceRepository();
        for (var i = 1; i <= 5; i++)
        {
            repo.Seed(new Invoice
            {
                Id = Guid.NewGuid(),
                TenantId = FixedTenantId,
                InvoiceNumber = $"INV-{i:D4}",
                Amount = i * 100m,
                IssuedDate = DateTimeOffset.UtcNow,
                IsDeleted = i == 5 // only the 5th is deleted
            });
        }

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: GET /invoices is called without any query parameter (includeDeleted defaults to false)
        var result = await controller.GetAll(includeDeleted: false);

        // Then: only 4 invoices are returned
        var ok = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Equal(4, invoices.Count);

        // And: the soft-deleted invoice is not included
        Assert.DoesNotContain(invoices, i => i.IsDeleted);
    }

    [Fact]
    public async Task Scenario2_GetInvoices_IncludeDeleted_ReturnsAllFive()
    {
        // Given: the same store — 5 invoices, 1 soft-deleted
        var repo = new CapturingInvoiceRepository();
        for (var i = 1; i <= 5; i++)
        {
            repo.Seed(new Invoice
            {
                Id = Guid.NewGuid(),
                TenantId = FixedTenantId,
                InvoiceNumber = $"INV-{i:D4}",
                Amount = i * 100m,
                IssuedDate = DateTimeOffset.UtcNow,
                IsDeleted = i == 5
            });
        }

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: GET /invoices?includeDeleted=true is called
        var result = await controller.GetAll(includeDeleted: true);

        // Then: all 5 invoices are returned, including the soft-deleted one
        var ok = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Equal(5, invoices.Count);
        Assert.Single(invoices, i => i.IsDeleted);
    }

    [Fact]
    public async Task Scenario2_GetInvoices_Default_ReturnsEmpty_WhenAllDeleted()
    {
        // Given: all invoices in the tenant are soft-deleted
        var repo = new CapturingInvoiceRepository();
        for (var i = 1; i <= 3; i++)
        {
            repo.Seed(new Invoice
            {
                Id = Guid.NewGuid(),
                TenantId = FixedTenantId,
                InvoiceNumber = $"INV-{i:D4}",
                Amount = 100m,
                IssuedDate = DateTimeOffset.UtcNow,
                IsDeleted = true,
                DeletedAt = DateTimeOffset.UtcNow.AddDays(-1)
            });
        }

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: GET /invoices is called with the default filter
        var result = await controller.GetAll(includeDeleted: false);

        // Then: the response is an empty list — no records are leaked
        var ok = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Empty(invoices);
    }

    [Fact]
    public async Task Scenario2_GetInvoices_TenantIsolation_OtherTenantsInvoicesNotReturned()
    {
        // Given: two tenants each with one invoice in the same in-memory store
        var otherTenantId = Guid.NewGuid();
        var repo = new CapturingInvoiceRepository();

        repo.Seed(new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = FixedTenantId,
            InvoiceNumber = "INV-0001",
            Amount = 100m,
            IssuedDate = DateTimeOffset.UtcNow
        });
        repo.Seed(new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = otherTenantId,
            InvoiceNumber = "INV-0002",
            Amount = 200m,
            IssuedDate = DateTimeOffset.UtcNow
        });

        var controller = new InvoicesController(repo, new NoopAuditService(), new StubTenantContext(), null!, null!, null!, null!, null!, null!);
        AuthorizeController(controller, FixedUserId);

        // When: GET /invoices is called (context is always FixedTenantId)
        var result = await controller.GetAll();

        // Then: only the invoice belonging to FixedTenantId is returned
        var ok = Assert.IsType<OkObjectResult>(result);
        var invoices = Assert.IsAssignableFrom<IEnumerable<Invoice>>(ok.Value).ToList();

        Assert.Single(invoices);
        Assert.All(invoices, i => Assert.Equal(FixedTenantId, i.TenantId));
    }

    // ── Scenario 3: No hard-delete endpoint exists ────────────────────────────

    private static readonly string RepositoriesDir = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "Repositories"));

    private static readonly string ControllersDir = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "Controllers"));

    /// <summary>
    /// Files that legitimately contain a raw "DELETE FROM" but aren't a soft-delete
    /// policy violation, along with why. New entries should be rare and justified —
    /// this is not an escape hatch for financial-record hard deletes.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> AllowedHardDeletes = new Dictionary<string, string>
    {
        ["InvoiceRepository.cs"] =
            "Deletes invoice_line_items to re-sync them wholesale during InvoiceRepository.UpdateAsync, " +
            "which is gated to status = 'draft' invoices only — a draft has no financial/audit significance " +
            "until it's sent, and its line items are immediately replaced within the same transaction.",
        ["OnboardingActionsController.cs"] =
            "Deletes the tenant/user/role rows for a self-service onboarding *cancellation*, before any " +
            "financial data (invoices, payments) exists for that tenant. The action writes its own audit " +
            "row to onboarding_cancellations first, and exists specifically so users can erase an incomplete " +
            "signup — soft-deleting here would leave PII behind that the user asked to remove.",
    }.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Scenario3_NoRepositoryFile_ContainsHardDeleteFromSql()
    {
        // Given: the API route table is represented by all repository .cs files
        Assert.True(Directory.Exists(RepositoriesDir),
            $"Repositories directory not found at: {RepositoriesDir}");

        var files = Directory.GetFiles(RepositoriesDir, "*.cs", SearchOption.TopDirectoryOnly);

        // When: each file is scanned for a raw SQL DELETE statement on a financial table
        var violations = files
            .Where(f => File.ReadAllText(f).Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .Where(name => !AllowedHardDeletes.ContainsKey(name!))
            .ToList();

        // Then: no unjustified hard-delete statement exists — all deletes of live
        // financial records are soft
        Assert.True(
            violations.Count == 0,
            $"Hard 'DELETE FROM' SQL found in: {string.Join(", ", violations)}. " +
            "Use SoftDeleteAsync instead, or add a justified entry to AllowedHardDeletes.");
    }

    [Fact]
    public void Scenario3_NoControllerFile_ContainsHardDeleteFromSql()
    {
        // Given: all controller source files
        Assert.True(Directory.Exists(ControllersDir),
            $"Controllers directory not found at: {ControllersDir}");

        var files = Directory.GetFiles(ControllersDir, "*.cs", SearchOption.TopDirectoryOnly);

        // When: each controller is inspected for raw SQL DELETE statements
        var violations = files
            .Where(f => File.ReadAllText(f).Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .Where(name => !AllowedHardDeletes.ContainsKey(name!))
            .ToList();

        // Then: no controller directly issues an unjustified SQL DELETE on a financial table
        Assert.True(
            violations.Count == 0,
            $"Hard 'DELETE FROM' SQL found in controller(s): {string.Join(", ", violations)}.");
    }

    [Fact]
    public void Scenario3_InvoicesController_DeleteAction_IsMappedToSoftDelete_NotHardDelete()
    {
        // Given: the InvoicesController registered in the API
        var controllerType = typeof(InvoicesController);

        // When: the DELETE action method is located by reflection
        var deleteMethod = controllerType
            .GetMethods()
            .FirstOrDefault(m => m.GetCustomAttributes(typeof(HttpDeleteAttribute), false).Length > 0);

        // Then: the method exists (DELETE endpoint is present for invoices)
        Assert.NotNull(deleteMethod);

        // And: its name indicates soft-delete, not hard-delete
        Assert.Contains("SoftDelete", deleteMethod!.Name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scenario3_JournalEntriesController_DeleteAction_IsMappedToSoftDelete_NotHardDelete()
    {
        // Given: the JournalEntriesController registered in the API
        var controllerType = typeof(JournalEntriesController);

        // When: the DELETE action method is located by reflection
        var deleteMethod = controllerType
            .GetMethods()
            .FirstOrDefault(m => m.GetCustomAttributes(typeof(HttpDeleteAttribute), false).Length > 0);

        // Then: the DELETE endpoint exists and delegates to soft-delete
        Assert.NotNull(deleteMethod);
        Assert.Contains("SoftDelete", deleteMethod!.Name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scenario3_AllIRepositoryInterfaces_ExposesSoftDeleteAsync_NotDeleteAsync()
    {
        // Given: every IRepository interface in the API assembly
        var assembly = typeof(IInvoiceRepository).Assembly;

        var repositoryInterfaces = assembly
            .GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Repository", StringComparison.Ordinal))
            .ToList();

        Assert.True(repositoryInterfaces.Count > 0, "No repository interfaces found.");

        // When: each interface is inspected for method names
        var hardDeleteMethods = repositoryInterfaces
            .SelectMany(i => i.GetMethods())
            .Where(m => m.Name.Equals("DeleteAsync", StringComparison.OrdinalIgnoreCase)
                     || m.Name.Equals("HardDeleteAsync", StringComparison.OrdinalIgnoreCase))
            .Select(m => $"{m.DeclaringType?.Name}.{m.Name}")
            .ToList();

        // Then: no repository exposes a method that implies a hard delete
        Assert.True(
            hardDeleteMethods.Count == 0,
            $"Hard-delete methods found: {string.Join(", ", hardDeleteMethods)}. " +
            "Rename to SoftDeleteAsync or remove.");
    }
}
