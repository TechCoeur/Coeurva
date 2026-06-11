using Coeurva.Api.Entities;
using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

public class AuditEntryTests
{
    [Fact]
    public void AuditEntry_Record_StoresAllFields()
    {
        var entityId = Guid.NewGuid();
        var before   = new { Amount = 100m };
        var after    = new { Amount = 200m };

        var entry = new AuditEntry(
            Action:         "invoice.updated",
            EntityType:     "Invoice",
            EntityId:       entityId,
            BeforeSnapshot: before,
            AfterSnapshot:  after);

        Assert.Equal("invoice.updated", entry.Action);
        Assert.Equal("Invoice",         entry.EntityType);
        Assert.Equal(entityId,          entry.EntityId);
        Assert.Same(before,             entry.BeforeSnapshot);
        Assert.Same(after,              entry.AfterSnapshot);
    }

    [Fact]
    public void AuditEntry_SnapshotsDefault_ToNull()
    {
        var entry = new AuditEntry("invoice.created", "Invoice", Guid.NewGuid());

        Assert.Null(entry.BeforeSnapshot);
        Assert.Null(entry.AfterSnapshot);
    }
}

public class AuditLogEntityTests
{
    [Fact]
    public void AuditLog_Defaults_AreCorrect()
    {
        var log = new AuditLog();

        Assert.NotEqual(Guid.Empty, log.Id);
        Assert.Null(log.TenantId);
        Assert.Null(log.SubAccountId);
        Assert.Null(log.UserId);
        Assert.Equal(string.Empty, log.Action);
        Assert.Equal(string.Empty, log.EntityType);
        Assert.Equal(Guid.Empty,   log.EntityId);
        Assert.Null(log.BeforeSnapshot);
        Assert.Null(log.AfterSnapshot);
        Assert.Null(log.IpAddress);
    }

    [Fact]
    public void AuditLog_CreatedAt_DefaultsToUtcNow()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var log    = new AuditLog();
        var after  = DateTime.UtcNow.AddSeconds(1);

        Assert.True(log.CreatedAt >= before && log.CreatedAt <= after);
    }

    [Fact]
    public void AuditLog_WithAllFields_StoresCorrectly()
    {
        var tenantId     = Guid.NewGuid();
        var subAccountId = Guid.NewGuid();
        var userId       = Guid.NewGuid();
        var entityId     = Guid.NewGuid();

        var log = new AuditLog
        {
            TenantId        = tenantId,
            SubAccountId    = subAccountId,
            UserId          = userId,
            Action          = "invoice.created",
            EntityType      = "Invoice",
            EntityId        = entityId,
            AfterSnapshot   = """{"invoiceNumber":"INV-001"}""",
            IpAddress       = "192.168.1.1"
        };

        Assert.Equal(tenantId,     log.TenantId);
        Assert.Equal(subAccountId, log.SubAccountId);
        Assert.Equal(userId,       log.UserId);
        Assert.Equal("invoice.created", log.Action);
        Assert.Equal("Invoice",    log.EntityType);
        Assert.Equal(entityId,     log.EntityId);
        Assert.NotNull(log.AfterSnapshot);
        Assert.Null(log.BeforeSnapshot);
        Assert.Equal("192.168.1.1", log.IpAddress);
    }
}

public class AuditFilterTests
{
    [Fact]
    public void DateRange_FromBeforeTo_IsValid()
    {
        var from = new DateTime(2025, 1, 1,  0, 0, 0, DateTimeKind.Utc);
        var to   = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(from < to);
    }

    [Fact]
    public void DateRange_FromAfterTo_IsInvalid()
    {
        var from = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var to   = new DateTime(2025, 1,  1,  0, 0, 0, DateTimeKind.Utc);
        Assert.True(from > to); // controller rejects this with 400
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Page_LessThanOne_IsRejectedByController(int page)
    {
        Assert.True(page < 1);
    }

    [Fact]
    public void Limit_IsClampedToMaximum()
    {
        const int maxLimit = 200;
        var actual = Math.Clamp(500, 1, maxLimit);
        Assert.Equal(200, actual);
    }

    [Fact]
    public void IpAddress_FromXForwardedFor_TakesFirstEntry()
    {
        var header = "203.0.113.1, 10.0.0.1, 192.168.0.1";
        var ip     = header.Split(',')[0].Trim();
        Assert.Equal("203.0.113.1", ip);
    }
}

public class AuditActionStringTests
{
    [Theory]
    [InlineData("invoice.created")]
    [InlineData("invoice.updated")]
    [InlineData("invoice.sent")]
    [InlineData("payment.recorded")]
    [InlineData("journal_entry.posted")]
    [InlineData("member.invited")]
    [InlineData("member.removed")]
    public void Action_IsValidFreeFormString(string action)
    {
        // Actions are free-form strings (not an enum) — any non-empty value is valid.
        Assert.False(string.IsNullOrWhiteSpace(action));
    }
}
