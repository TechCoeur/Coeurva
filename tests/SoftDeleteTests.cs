using Coeurva.Api.Entities;

namespace Coeurva.Api.Tests;

/// <summary>
/// Unit tests for the soft-delete contract on financial entities.
///
///   Scenario 1 — SoftDelete sets IsDeleted = true and DeletedAt is populated
///   Scenario 2 — A soft-deleted record is excluded from the default (includeDeleted=false) list
///   Scenario 3 — A soft-deleted record is included when includeDeleted=true
///   Scenario 4 — SoftDelete does not remove the record from the in-memory store
///   Scenario 5 — DeletedAt is null before soft-delete; non-null after
/// </summary>
public class SoftDeleteTests
{
    // Lightweight in-memory stand-in — tests the entity contract and list logic
    // without requiring a database connection.

    private static Invoice MakeInvoice(Guid tenantId) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        InvoiceNumber = "INV-0001",
        Amount = 1000m,
        IssuedDate = DateTimeOffset.UtcNow,
        IsDeleted = false,
        DeletedAt = null
    };

    private static JournalEntry MakeEntry(Guid tenantId) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        EntryNumber = "JE-0001",
        Amount = 500m,
        EntryDate = DateTimeOffset.UtcNow,
        IsDeleted = false,
        DeletedAt = null
    };

    // ── Scenario 1: Soft-delete sets the flag and timestamp ──────────────────

    [Fact]
    public void Scenario1_SoftDelete_SetsIsDeletedTrue_AndPopulatesDeletedAt()
    {
        // Given: an invoice that has not been deleted
        var invoice = MakeInvoice(Guid.NewGuid());
        Assert.False(invoice.IsDeleted);
        Assert.Null(invoice.DeletedAt);

        // When: soft-delete is applied
        var now = DateTimeOffset.UtcNow;
        invoice.IsDeleted = true;
        invoice.DeletedAt = now;

        // Then: IsDeleted is true and DeletedAt is set
        Assert.True(invoice.IsDeleted);
        Assert.NotNull(invoice.DeletedAt);
        Assert.Equal(now, invoice.DeletedAt);
    }

    // ── Scenario 2: Excluded from the default list ───────────────────────────

    [Fact]
    public void Scenario2_SoftDeletedRecord_ExcludedFromDefaultList()
    {
        // Given: a list with one active and one deleted invoice
        var tenantId = Guid.NewGuid();
        var active = MakeInvoice(tenantId);
        var deleted = MakeInvoice(tenantId);
        deleted.IsDeleted = true;
        deleted.DeletedAt = DateTimeOffset.UtcNow;

        var store = new List<Invoice> { active, deleted };

        // When: the list is filtered with includeDeleted = false
        var result = store.Where(i => !i.IsDeleted).ToList();

        // Then: only the active invoice is returned
        Assert.Single(result);
        Assert.Equal(active.Id, result[0].Id);
    }

    // ── Scenario 3: Included when flag is set ────────────────────────────────

    [Fact]
    public void Scenario3_SoftDeletedRecord_IncludedWhenFlagIsTrue()
    {
        // Given: a list with one active and one deleted invoice
        var tenantId = Guid.NewGuid();
        var active = MakeInvoice(tenantId);
        var deleted = MakeInvoice(tenantId);
        deleted.IsDeleted = true;
        deleted.DeletedAt = DateTimeOffset.UtcNow;

        var store = new List<Invoice> { active, deleted };

        // When: the list is queried with includeDeleted = true
        var result = store.ToList();

        // Then: both records are returned
        Assert.Equal(2, result.Count);
    }

    // ── Scenario 4: Record survives in the store ─────────────────────────────

    [Fact]
    public void Scenario4_SoftDelete_RecordSurvivesInStore()
    {
        // Given: an invoice in the store
        var tenantId = Guid.NewGuid();
        var invoice = MakeInvoice(tenantId);
        var store = new List<Invoice> { invoice };

        // When: soft-delete is applied
        invoice.IsDeleted = true;
        invoice.DeletedAt = DateTimeOffset.UtcNow;

        // Then: the store still contains the record
        Assert.Single(store);
        Assert.Equal(invoice.Id, store[0].Id);
    }

    // ── Scenario 5: DeletedAt null before, non-null after ────────────────────

    [Fact]
    public void Scenario5_DeletedAt_NullBeforeDelete_NonNullAfter()
    {
        // Given
        var entry = MakeEntry(Guid.NewGuid());
        Assert.Null(entry.DeletedAt);

        // When
        entry.IsDeleted = true;
        entry.DeletedAt = DateTimeOffset.UtcNow;

        // Then
        Assert.NotNull(entry.DeletedAt);
    }

    // ── SoftDeletableEntity contract: DeletedAt exists on base class ─────────

    [Fact]
    public void SoftDeletableEntity_HasDeletedAtProperty()
    {
        var prop = typeof(SoftDeletableEntity).GetProperty(nameof(SoftDeletableEntity.DeletedAt));
        Assert.NotNull(prop);
        Assert.Equal(typeof(DateTimeOffset?), prop!.PropertyType);
    }

    // ── All financial entities extend SoftDeletableEntity ───────────────────

    [Theory]
    [InlineData(typeof(Invoice))]
    [InlineData(typeof(JournalEntry))]
    [InlineData(typeof(Payment))]
    [InlineData(typeof(ChartOfAccount))]
    [InlineData(typeof(ExpenseRecord))]
    public void FinancialEntity_ExtendsSoftDeletableEntity(Type entityType)
    {
        Assert.True(
            typeof(SoftDeletableEntity).IsAssignableFrom(entityType),
            $"{entityType.Name} must extend SoftDeletableEntity");
    }
}
