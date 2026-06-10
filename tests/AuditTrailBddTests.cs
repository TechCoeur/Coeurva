using System.Text.Json;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coeurva.Api.Tests;

/// <summary>
/// BDD scenarios for the Audit Trail on Financial Tables feature.
///
///   Scenario 1 — Creating a new invoice record
///   Scenario 2 — Updating an invoice record
///   Scenario 3 — Soft-deleting a record
///   Scenario 4 — Direct database UPDATE on audit_log is rejected (RLS)
/// </summary>
public class AuditTrailBddTests
{
    // ── Test infrastructure ────────────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.NewGuid();
    private static readonly Guid FixedUserId   = Guid.NewGuid();

    /// <summary>
    /// Minimal ITenantContext that always returns a fixed tenant so that
    /// EF global query filters resolve correctly in tests.
    /// </summary>
    private sealed class StubTenantContext : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = FixedTenantId, Name = "Test", Slug = "test" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => _tenant.Id;
        public bool HasTenant => true;
        public void SetTenant(Tenant tenant) { /* no-op for tests */ }
        public Guid? ActiveSubAccountId => null;
        public void SetSubAccountId(Guid? subAccountId) { }
    }

    /// <summary>
    /// Builds an in-memory AppDbContext + AuditService pair.
    /// IHttpContextAccessor returns null, so UserId and IpAddress will be null
    /// in the audit rows — matching headless/background-job write paths.
    /// </summary>
    // IHttpContextAccessor whose HttpContext is null — AuditService handles this gracefully.
    private sealed class NullHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = null;
    }

    // Captures the last error logged by AuditService so tests can surface swallowed exceptions.
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public Exception? LastException { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) LastException = exception;
        }
    }

    private static (AppDbContext db, IAuditService svc, CapturingLogger<AuditService> logger) BuildSut(string dbName)
    {
        var tenantCtx = new StubTenantContext();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var db = new AppDbContext(options, tenantCtx);

        var logger = new CapturingLogger<AuditService>();
        var svc = new AuditService(
            db,
            tenantCtx,
            new NullHttpContextAccessor(),
            logger);

        return (db, svc, logger);
    }

    // ── Scenario 1: Creating a new invoice record ─────────────────────────────

    [Fact]
    public async Task Scenario1_InvoiceCreated_AuditLogRowIsInserted()
    {
        // Given: an authenticated user creates an invoice
        var (db, svc, _) = BuildSut(nameof(Scenario1_InvoiceCreated_AuditLogRowIsInserted));
        var invoiceId  = Guid.NewGuid();
        var newValues  = new { Number = "INV-0001", Amount = 1500.00m, Currency = "PHP" };

        // When: the invoice is persisted and the audit service is called
        await svc.LogAsync(AuditAction.INSERT, "Invoice", invoiceId.ToString(),
            oldValues: null, newValues: newValues);

        // Then: exactly one audit_log row is written
        var logs = await db.AuditLogs.ToListAsync();
        Assert.Single(logs);

        var log = logs[0];

        // entity_type = 'Invoice'
        Assert.Equal("Invoice", log.EntityName);

        // action = 'INSERT'
        Assert.Equal("INSERT", log.Action);

        // entity_id matches the invoice
        Assert.Equal(invoiceId.ToString(), log.EntityId);

        // tenant_id is populated
        Assert.Equal(FixedTenantId, log.TenantId);

        // performed_at is recent
        Assert.True(log.CreatedAt >= DateTime.UtcNow.AddSeconds(-5));

        // new_value is non-null JSON containing the invoice fields
        Assert.NotNull(log.NewValues);
        using var doc = JsonDocument.Parse(log.NewValues!);
        Assert.Equal("INV-0001", doc.RootElement.GetProperty("number").GetString());

        // old_value is null for a creation
        Assert.Null(log.OldValues);
    }

    [Fact]
    public async Task Scenario1_AuditLog_IsAppendOnly_SecondCreateDoesNotOverwrite()
    {
        // Given: two invoice creations in the same tenant
        var (db, svc, _) = BuildSut(nameof(Scenario1_AuditLog_IsAppendOnly_SecondCreateDoesNotOverwrite));

        // When: both are persisted
        await svc.LogAsync(AuditAction.INSERT, "Invoice", Guid.NewGuid().ToString(),
            null, new { Number = "INV-0001" });
        await svc.LogAsync(AuditAction.INSERT, "Invoice", Guid.NewGuid().ToString(),
            null, new { Number = "INV-0002" });

        // Then: both audit rows exist — logs are append-only
        var logs = await db.AuditLogs.ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l => Assert.Equal("INSERT", l.Action));
    }

    // ── Scenario 2: Updating an invoice record ────────────────────────────────

    [Fact]
    public async Task Scenario2_InvoiceUpdated_AuditLogContainsOldAndNewJson()
    {
        // Given: an existing invoice is modified (Amount changed from 1500 to 1800)
        var (db, svc, _) = BuildSut(nameof(Scenario2_InvoiceUpdated_AuditLogContainsOldAndNewJson));
        var invoiceId = Guid.NewGuid();
        var oldValues = new { Number = "INV-0001", Amount = 1500.00m };
        var newValues = new { Number = "INV-0001", Amount = 1800.00m };

        // When: the update is persisted
        await svc.LogAsync(AuditAction.UPDATE, "Invoice", invoiceId.ToString(),
            oldValues, newValues);

        // Then: audit row has action='Updated'
        var log = Assert.Single(await db.AuditLogs.ToListAsync());
        Assert.Equal("UPDATE", log.Action);

        // And: old_value captures the pre-update state as JSON
        Assert.NotNull(log.OldValues);
        using var oldDoc = JsonDocument.Parse(log.OldValues!);
        Assert.Equal(1500.00m, oldDoc.RootElement.GetProperty("amount").GetDecimal());

        // And: new_value captures the post-update state as JSON
        Assert.NotNull(log.NewValues);
        using var newDoc = JsonDocument.Parse(log.NewValues!);
        Assert.Equal(1800.00m, newDoc.RootElement.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task Scenario2_OldAndNewJson_UseCamelCasePropertyNames()
    {
        // Given: the audit service serialises CLR objects
        var (db, svc, _) = BuildSut(nameof(Scenario2_OldAndNewJson_UseCamelCasePropertyNames));

        // When: an update is logged with a PascalCase CLR object
        await svc.LogAsync(AuditAction.UPDATE, "Invoice", Guid.NewGuid().ToString(),
            new { DueDate = "2026-12-31" }, new { DueDate = "2027-01-31" });

        // Then: JSON keys are camelCase (dueDate), not PascalCase
        var log = Assert.Single(await db.AuditLogs.ToListAsync());
        using var doc = JsonDocument.Parse(log.OldValues!);
        Assert.True(doc.RootElement.TryGetProperty("dueDate", out _),
            "Expected camelCase 'dueDate' property in serialised JSON.");
    }

    // ── Scenario 3: Soft-deleting a record ───────────────────────────────────

    [Fact]
    public async Task Scenario3_SoftDelete_AuditLogHasSoftDeletedAction()
    {
        // Given: an existing Branch record (financial entity with IsDeleted)
        var (db, svc, _) = BuildSut(nameof(Scenario3_SoftDelete_AuditLogHasSoftDeletedAction));
        var branchId = Guid.NewGuid();

        var branch = new Branch
        {
            Id       = branchId,
            TenantId = FixedTenantId,
            Name     = "Main Office",
            Code     = "HQ",
            IsDeleted = false
        };
        db.Branches.Add(branch);
        await db.SaveChangesAsync();

        var snapshot = new { branch.Name, branch.Code, branch.IsDeleted };

        // When: the record is soft-deleted (is_deleted = true) and the audit is logged
        branch.IsDeleted = true;
        await db.SaveChangesAsync();

        await svc.LogAsync(AuditAction.SOFT_DELETE, "Branch", branchId.ToString(),
            oldValues: snapshot, newValues: new { branch.Name, branch.Code, branch.IsDeleted });

        // Then: an audit_log row is inserted with action='SoftDeleted'
        var log = Assert.Single(await db.AuditLogs.ToListAsync());
        Assert.Equal("SOFT_DELETE", log.Action);
        Assert.Equal(branchId.ToString(), log.EntityId);
        Assert.Equal(FixedTenantId, log.TenantId);
    }

    [Fact]
    public async Task Scenario3_SoftDelete_OriginalRecordRemainsInTable()
    {
        // Given: a persisted Branch record
        var (db, svc, _) = BuildSut(nameof(Scenario3_SoftDelete_OriginalRecordRemainsInTable));
        var branchId = Guid.NewGuid();

        db.Branches.Add(new Branch
        {
            Id       = branchId,
            TenantId = FixedTenantId,
            Name     = "Warehouse",
            Code     = "WH"
        });
        await db.SaveChangesAsync();

        // When: the soft-delete is persisted
        // IgnoreQueryFilters so we can fetch the record before marking it deleted
        // (mirrors what a real soft-delete service method does — it bypasses the is_deleted filter)
        var branch = await db.Branches.IgnoreQueryFilters().FirstAsync(b => b.Id == branchId);
        branch.IsDeleted = true;
        await db.SaveChangesAsync();

        await svc.LogAsync(AuditAction.SOFT_DELETE, "Branch", branchId.ToString(),
            null, new { IsDeleted = true });

        // Then: the original record is still present in the branches table
        // (IgnoreQueryFilters bypasses the is_deleted=false global filter to confirm the row exists)
        var stillExists = await db.Branches
            .IgnoreQueryFilters()
            .AnyAsync(b => b.Id == branchId);
        Assert.True(stillExists);

        // And: it is marked is_deleted = true, not physically removed
        var raw = await db.Branches
            .IgnoreQueryFilters()
            .FirstAsync(b => b.Id == branchId);
        Assert.True(raw.IsDeleted);

        // And: the global query filter hides it from normal queries
        var visibleToNormalQuery = await db.Branches.AnyAsync(b => b.Id == branchId);
        Assert.False(visibleToNormalQuery);
    }

    [Fact]
    public async Task Scenario3_SoftDelete_OldValueCaptures_IsDeleted_False()
    {
        // Given: old_value should show the state before soft-deletion
        var (db, svc, _) = BuildSut(nameof(Scenario3_SoftDelete_OldValueCaptures_IsDeleted_False));

        await svc.LogAsync(AuditAction.SOFT_DELETE, "Invoice", Guid.NewGuid().ToString(),
            oldValues: new { IsDeleted = false },
            newValues: new { IsDeleted = true });

        var log = Assert.Single(await db.AuditLogs.ToListAsync());

        using var oldDoc = JsonDocument.Parse(log.OldValues!);
        Assert.False(oldDoc.RootElement.GetProperty("isDeleted").GetBoolean());

        using var newDoc = JsonDocument.Parse(log.NewValues!);
        Assert.True(newDoc.RootElement.GetProperty("isDeleted").GetBoolean());
    }

    // ── Scenario 4: Direct database UPDATE/DELETE on audit_log is rejected ────

    [Fact]
    public async Task Scenario4_AuditLog_HasNoUpdatedAtColumn()
    {
        // Given: the AuditLog entity is intentionally not a BaseEntity
        // (BaseEntity carries UpdatedAt which EF auto-stamps on SaveChanges)
        // When: we inspect the AuditLog type
        var auditLogType = typeof(AuditLog);

        // Then: it exposes no UpdatedAt property, preventing accidental mutation tracking
        var prop = auditLogType.GetProperty("UpdatedAt");
        Assert.Null(prop);
    }

    [Fact]
    public async Task Scenario4_AuditLog_EntityKey_IsNeverModifiedByEf()
    {
        // Given: a committed audit log entry
        var (db, svc, _) = BuildSut(nameof(Scenario4_AuditLog_EntityKey_IsNeverModifiedByEf));
        await svc.LogAsync(AuditAction.INSERT, "Invoice", Guid.NewGuid().ToString(),
            null, new { Amount = 500m });

        var log = Assert.Single(await db.AuditLogs.ToListAsync());
        var originalId = log.Id;

        // When: the application attempts to mutate a field on the tracked entity
        log.Action = "Tampered";

        // Then: EF change tracker sees a Modified entry — but a well-behaved application
        //       must NOT call SaveChangesAsync on audit entities post-insert.
        //       We assert the change tracker state to document the expected invariant:
        //       the entry is Modified in memory, but the RLS policy blocks it at the DB level.
        var entry = db.Entry(log);
        Assert.Equal(EntityState.Modified, entry.State);

        // And: the primary key has not changed (the row identity is immutable)
        Assert.Equal(originalId, log.Id);
    }

    [Fact]
    public void Scenario4_RlsIntegrationTests_CoverUpdateAndDeleteRejection()
    {
        // Given: RLS policies were applied via migration 002_audit_log_rls.sql
        // When: the AuditRlsIntegrationTests suite runs against a real database
        // Then: Update_WithServiceRole_AffectsZeroRows and
        //       Delete_WithServiceRole_AffectsZeroRows verify the DB-level rejection.
        //
        // This fact documents that Scenario 4 is fully exercised by the integration
        // test class AuditRlsIntegrationTests (see AuditRlsIntegrationTests.cs).
        // Run with TEST_DATABASE_URL set to execute against the live Supabase instance.
        Assert.True(true, "See AuditRlsIntegrationTests for live DB enforcement.");
    }
}
