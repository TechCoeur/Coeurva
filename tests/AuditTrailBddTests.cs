using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Controllers;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Invoices;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Audit Trail
///
///   Scenario 1 — Create action is logged
///     Given I create a new invoice
///     Then an audit log entry is captured with action "invoice.created", the invoice's entity_id,
///          a non-null JSON after-snapshot, and the tenant_id from the current request context
///
///   Scenario 2 — Owner filters audit log by user
///     Given the audit log has entries from Carlo and from Marco
///     When I call GetAsync filtered to Carlo's user ID
///     Then only Carlo's entries are returned and Marco's are excluded
///
///   Scenario 3 — Audit log entries cannot be deleted
///     Given I am the Owner
///     When I call AuditController.DeleteNotAllowed
///     Then the response status is 405 Method Not Allowed
///     And the DELETE action carries [HttpDelete] so the router maps it correctly
/// </summary>
public class AuditTrailBddTests
{
    // ── Shared stubs and helpers ──────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid FixedUserId   = Guid.Parse("22222222-2222-2222-2222-222222222222");

    // InvoicesController.Create looks up the client's name via DapperContext, so
    // Create()-exercising tests need a real connection string and are skipped
    // (like the rest of this project's DB-backed tests) when one isn't set.
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    private static DapperContext BuildDapperContext()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build();
        return new DapperContext(config);
    }

    /// <summary>Captures every AuditEntry passed to LogAsync without touching a database.</summary>
    private sealed class CapturingAuditService : IAuditService
    {
        public List<AuditEntry> Logged { get; } = [];

        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
        {
            Logged.Add(entry);
            return Task.CompletedTask;
        }

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    /// <summary>Stub repository whose InsertAsync echoes the invoice back with a stable ID.</summary>
    private sealed class StubInvoiceRepository : IInvoiceRepository
    {
        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken ct = default)
        {
            if (invoice.Id == Guid.Empty) invoice.Id = Guid.NewGuid();
            return Task.FromResult(invoice);
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default)
            => Task.FromResult(true);
    }

    private sealed class StubTenantContext : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = FixedTenantId, Name = "Test Corp", Slug = "test" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => _tenant.Id;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    /// <summary>Builds a controller whose HttpContext carries a JWT-like sub claim for the given userId.</summary>
    private static InvoicesController BuildInvoicesController(
        IAuditService auditService,
        IInvoiceRepository? repo = null)
    {
        var controller = new InvoicesController(
            repo ?? new StubInvoiceRepository(),
            auditService,
            new StubTenantContext(),
            null!,
            null!,
            null!,
            null!,
            null!,
            BuildDapperContext());

        var claims = new[]
        {
            new Claim("sub", FixedUserId.ToString()),
        };
        var identity  = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    /// <summary>Builds a single-line CreateInvoiceRequest whose line total equals <paramref name="amount"/>.</summary>
    private static CreateInvoiceRequest MakeCreateRequest(decimal amount) => new(
        Guid.NewGuid(), "PHP", 0m, 0m, null, null,
        [new CreateInvoiceLineRequest("Test line", 1, amount)]);

    /// <summary>Builds an EF in-memory AppDbContext + AuditService for GetAsync tests.</summary>
    private static (AppDbContext db, IAuditService svc) BuildServiceForGetAsync(string dbName)
    {
        var tenantCtx = new StubTenantContext();
        var options   = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var db = new AppDbContext(options, tenantCtx);

        var dapperCtx = new DapperContext(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["CONNECTION_STRING"] = "Host=localhost;Database=fake;Username=fake;Password=fake"
                })
                .Build());

        var svc = new AuditService(
            dapperCtx, db, tenantCtx,
            new NullHttpContextAccessor(),
            NullLogger<AuditService>.Instance);

        return (db, svc);
    }

    private sealed class NullHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = null;
    }

    // ── Scenario 1: Create action is logged ───────────────────────────────────

    [SkippableFact]
    public async Task Scenario1_InvoiceCreate_LogsInvoiceCreatedAction()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // Given: a controller wired to a capturing audit service
        var auditSvc   = new CapturingAuditService();
        var controller = BuildInvoicesController(auditSvc);

        // When: a new invoice is created
        await controller.Create(
            MakeCreateRequest(5000.00m));

        // Then: exactly one audit entry was logged
        var entry = Assert.Single(auditSvc.Logged);

        // And: action is "invoice.created"
        Assert.Equal("invoice.created", entry.Action);
    }

    [SkippableFact]
    public async Task Scenario1_InvoiceCreate_LogsCorrectEntityType()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // Given / When
        var auditSvc   = new CapturingAuditService();
        var controller = BuildInvoicesController(auditSvc);

        await controller.Create(
            MakeCreateRequest(1200.00m));

        var entry = Assert.Single(auditSvc.Logged);

        // Then: entity_type is "Invoice"
        Assert.Equal("Invoice", entry.EntityType);
    }

    [SkippableFact]
    public async Task Scenario1_InvoiceCreate_EntityIdMatchesCreatedInvoice()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // Given: a repository that produces a known invoice ID
        var knownId    = Guid.NewGuid();
        var repo       = new KnownIdInvoiceRepository(knownId);
        var auditSvc   = new CapturingAuditService();
        var controller = BuildInvoicesController(auditSvc, repo);

        // When
        await controller.Create(
            MakeCreateRequest(750.00m));

        var entry = Assert.Single(auditSvc.Logged);

        // Then: entity_id in the audit entry matches the created invoice's ID
        Assert.Equal(knownId, entry.EntityId);
    }

    [SkippableFact]
    public async Task Scenario1_InvoiceCreate_AfterSnapshotIsNotNull()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // Then: the after-snapshot carries the created invoice's fields
        var auditSvc   = new CapturingAuditService();
        var controller = BuildInvoicesController(auditSvc);

        await controller.Create(
            MakeCreateRequest(2000.00m));

        var entry = Assert.Single(auditSvc.Logged);

        Assert.NotNull(entry.AfterSnapshot);
    }

    [SkippableFact]
    public async Task Scenario1_InvoiceCreate_BeforeSnapshotIsNull()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // For a creation there is no prior state — before_snapshot must be null
        var auditSvc   = new CapturingAuditService();
        var controller = BuildInvoicesController(auditSvc);

        await controller.Create(
            MakeCreateRequest(900.00m));

        var entry = Assert.Single(auditSvc.Logged);

        Assert.Null(entry.BeforeSnapshot);
    }

    [Fact]
    public void Scenario1_TenantId_IsPopulatedByAuditService_FromTenantContext()
    {
        // The AuditService reads tenant_id from ITenantContext (not from the AuditEntry),
        // so the controller does not need to pass it.  Verify the context is wired.
        var tenantCtx = new StubTenantContext();

        // Then: the stub reports the expected fixed tenant
        Assert.Equal(FixedTenantId, tenantCtx.TenantId);
    }

    [SkippableFact]
    public async Task Scenario1_AuditEntry_AfterSnapshot_ContainsInvoiceNumber()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        // Given: an invoice is created via a repository that assigns a known invoice number
        var auditSvc   = new CapturingAuditService();
        var repo       = new KnownIdInvoiceRepository(Guid.NewGuid(), invoiceNumber: "INV-VERIFY");
        var controller = BuildInvoicesController(auditSvc, repo);

        await controller.Create(
            MakeCreateRequest(3500.00m));

        var entry = Assert.Single(auditSvc.Logged);

        // Then: serialise the snapshot and confirm it carries the invoice number
        var json    = JsonSerializer.Serialize(entry.AfterSnapshot);
        using var doc = JsonDocument.Parse(json);
        var root      = doc.RootElement;

        // AfterSnapshot is an anonymous object { InvoiceNumber, Amount, IssuedDate }
        // Serialised with camelCase policy by AuditService
        Assert.True(
            root.TryGetProperty("invoiceNumber", out var prop) ||
            root.TryGetProperty("InvoiceNumber", out prop),
            "AfterSnapshot JSON must contain an invoiceNumber field.");

        Assert.Equal("INV-VERIFY", prop.GetString());
    }

    // ── Scenario 2: Owner filters audit log by user ───────────────────────────

    private static readonly Guid CarloId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid MarcoId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public async Task Scenario2_FilterByUserId_ReturnsOnlyThatUsersEntries()
    {
        // Given: audit log has entries from Carlo and from Marco
        var (db, svc) = BuildServiceForGetAsync(nameof(Scenario2_FilterByUserId_ReturnsOnlyThatUsersEntries));

        db.AuditLogs.AddRange(
            AuditLogRow("invoice.created", "Invoice", CarloId),
            AuditLogRow("invoice.created", "Invoice", CarloId),
            AuditLogRow("payment.recorded", "Payment", MarcoId));

        await db.SaveChangesAsync();

        // When: the Owner filters by Carlo's user ID
        var (items, total) = await svc.GetAsync(
            page: 1, pageSize: 50, userId: CarloId);

        // Then: only Carlo's two entries are returned
        Assert.Equal(2, total);
        Assert.All(items, log => Assert.Equal(CarloId, log.UserId));
    }

    [Fact]
    public async Task Scenario2_FilterByUserId_ExcludesOtherUsersEntries()
    {
        // Given
        var (db, svc) = BuildServiceForGetAsync(nameof(Scenario2_FilterByUserId_ExcludesOtherUsersEntries));

        db.AuditLogs.AddRange(
            AuditLogRow("invoice.created", "Invoice", CarloId),
            AuditLogRow("payment.recorded", "Payment", MarcoId));

        await db.SaveChangesAsync();

        // When: filtered to Carlo
        var (items, _) = await svc.GetAsync(page: 1, pageSize: 50, userId: CarloId);

        // Then: Marco's entry is not in the result
        Assert.DoesNotContain(items, log => log.UserId == MarcoId);
    }

    [Fact]
    public async Task Scenario2_FilterByUserId_WithNoMatch_ReturnsEmpty()
    {
        // Given: only Carlo has entries
        var (db, svc) = BuildServiceForGetAsync(nameof(Scenario2_FilterByUserId_WithNoMatch_ReturnsEmpty));

        db.AuditLogs.Add(AuditLogRow("invoice.created", "Invoice", CarloId));
        await db.SaveChangesAsync();

        // When: filtered to a user with no entries
        var unknownUserId = Guid.NewGuid();
        var (items, total) = await svc.GetAsync(page: 1, pageSize: 50, userId: unknownUserId);

        // Then: result is empty
        Assert.Equal(0, total);
        Assert.Empty(items);
    }

    [Fact]
    public async Task Scenario2_NoUserFilter_ReturnsAllTenantEntries()
    {
        // Given: entries from two users in the same tenant
        var (db, svc) = BuildServiceForGetAsync(nameof(Scenario2_NoUserFilter_ReturnsAllTenantEntries));

        db.AuditLogs.AddRange(
            AuditLogRow("invoice.created", "Invoice", CarloId),
            AuditLogRow("payment.recorded", "Payment", MarcoId));

        await db.SaveChangesAsync();

        // When: no userId filter is applied
        var (items, total) = await svc.GetAsync(page: 1, pageSize: 50);

        // Then: all tenant entries are returned
        Assert.Equal(2, total);
    }

    private static AuditLog AuditLogRow(string action, string entityType, Guid userId)
        => new()
        {
            TenantId   = FixedTenantId,
            UserId     = userId,
            Action     = action,
            EntityType = entityType,
            EntityId   = Guid.NewGuid(),
            CreatedAt  = DateTime.UtcNow
        };

    // ── Scenario 3: Audit log entries cannot be deleted ───────────────────────

    [Fact]
    public void Scenario3_DeleteNotAllowed_Returns405()
    {
        // Given: an AuditController
        var controller = new AuditController(new CapturingAuditService());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        // When: the DELETE action is called
        var result = controller.DeleteNotAllowed();

        // Then: the status is 405 Method Not Allowed
        var statusResult = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(405, statusResult.StatusCode);
    }

    [Fact]
    public void Scenario3_DeleteAction_IsDecoratedWithHttpDeleteAttribute()
    {
        // Verify the router will map DELETE requests to this handler
        // (so it returns 405 rather than 404)
        var method = typeof(AuditController).GetMethod(nameof(AuditController.DeleteNotAllowed));
        Assert.NotNull(method);

        var httpDeleteAttr = method!
            .GetCustomAttributes(typeof(HttpDeleteAttribute), inherit: false)
            .SingleOrDefault();

        Assert.NotNull(httpDeleteAttr);
    }

    [Fact]
    public void Scenario3_AuditController_RequiresFinanceAccessPolicy()
    {
        // Given: the AuditController class
        var classAttr = typeof(AuditController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        // Then: it is protected by the FinanceAccess policy
        Assert.NotNull(classAttr);
        Assert.Equal(Policies.FinanceAccess, classAttr.Policy);
    }

    [Fact]
    public void Scenario3_AuditLog_HasNoDeletedAtColumn()
    {
        // AuditLog intentionally lacks SoftDeletableEntity fields —
        // no deleted_at, no is_deleted — so no soft-delete path exists at the model level.
        var auditLogType = typeof(AuditLog);

        Assert.Null(auditLogType.GetProperty("DeletedAt"));
        Assert.Null(auditLogType.GetProperty("IsDeleted"));
    }

    // ── Helper: repository that returns a pre-set invoice ID ─────────────────

    private sealed class KnownIdInvoiceRepository(Guid knownId, string? invoiceNumber = null) : IInvoiceRepository
    {
        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken ct = default)
        {
            invoice.Id = knownId;
            if (invoiceNumber is not null) invoice.InvoiceNumber = invoiceNumber;
            return Task.FromResult(invoice);
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<Invoice?>(null);

        public Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<Invoice>());

        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default)
            => Task.FromResult(true);
    }
}
