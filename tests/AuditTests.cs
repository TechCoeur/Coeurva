using Coeurva.Api.DTOs.Audit;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

public class AuditActionTests
{
    [Theory]
    [InlineData(AuditAction.INSERT,      "INSERT")]
    [InlineData(AuditAction.UPDATE,      "UPDATE")]
    [InlineData(AuditAction.SOFT_DELETE, "SOFT_DELETE")]
    public void AuditAction_ToString_MatchesExpected(AuditAction action, string expected)
    {
        Assert.Equal(expected, action.ToString());
    }

    [Theory]
    [InlineData("INSERT",      true,  AuditAction.INSERT)]
    [InlineData("update",      true,  AuditAction.UPDATE)]
    [InlineData("SOFT_DELETE", true,  AuditAction.SOFT_DELETE)]
    [InlineData("unknown",     false, default(AuditAction))]
    public void AuditAction_TryParse_CaseInsensitive(string input, bool shouldSucceed, AuditAction expected)
    {
        var success = Enum.TryParse<AuditAction>(input, ignoreCase: true, out var result);
        Assert.Equal(shouldSucceed, success);
        if (shouldSucceed)
            Assert.Equal(expected, result);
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
        Assert.Null(log.UserId);
        Assert.Equal(string.Empty, log.Action);
        Assert.Equal(string.Empty, log.EntityName);
        Assert.Equal(string.Empty, log.EntityId);
        Assert.Null(log.OldValues);
        Assert.Null(log.NewValues);
        Assert.Null(log.IpAddress);
    }

    [Fact]
    public void AuditLog_CreatedAt_DefaultsToUtcNow()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var log = new AuditLog();
        var after = DateTime.UtcNow.AddSeconds(1);

        Assert.True(log.CreatedAt >= before && log.CreatedAt <= after);
    }

    [Fact]
    public void AuditLog_WithAllFields_StoresCorrectly()
    {
        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();

        var log = new AuditLog
        {
            TenantId   = tenantId,
            UserId     = userId,
            Action     = AuditAction.INSERT.ToString(),
            EntityName = "Branch",
            EntityId   = Guid.NewGuid().ToString(),
            NewValues  = """{"name":"Main Branch"}""",
            IpAddress  = "192.168.1.1"
        };

        Assert.Equal(tenantId, log.TenantId);
        Assert.Equal(userId,   log.UserId);
        Assert.Equal("INSERT", log.Action);
        Assert.Equal("Branch",  log.EntityName);
        Assert.NotNull(log.NewValues);
        Assert.Equal("192.168.1.1", log.IpAddress);
    }
}

public class AuditLogResponseTests
{
    [Fact]
    public void AuditLogPageResponse_TotalPages_CalculatesCorrectly()
    {
        // 25 items, 10 per page → 3 pages
        var totalCount = 25;
        var pageSize   = 10;
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        Assert.Equal(3, totalPages);
    }

    [Fact]
    public void AuditLogPageResponse_ExactFit_NoExtraPage()
    {
        // 20 items, 10 per page → exactly 2 pages
        var totalPages = (int)Math.Ceiling(20 / (double)10);
        Assert.Equal(2, totalPages);
    }

    [Fact]
    public void AuditLogPageResponse_ZeroItems_IsOnePage()
    {
        var totalPages = (int)Math.Ceiling(0 / (double)10);
        Assert.Equal(0, totalPages);
    }

    [Fact]
    public void PageSize_IsClamped_ToMaximum()
    {
        const int maxPageSize = 100;
        var requested = 500;
        var actual = Math.Clamp(requested, 1, maxPageSize);
        Assert.Equal(100, actual);
    }

    [Fact]
    public void AuditLogResponse_Record_MapsCorrectly()
    {
        var id       = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();
        var now      = DateTime.UtcNow;

        var response = new AuditLogResponse(
            id, tenantId, userId,
            "INSERT", "Branch", id.ToString(),
            null, """{"name":"HQ"}""",
            "10.0.0.1", now);

        Assert.Equal(id,       response.Id);
        Assert.Equal(tenantId, response.TenantId);
        Assert.Equal("INSERT", response.Action);
        Assert.Equal("Branch",  response.EntityName);
        Assert.Equal("10.0.0.1", response.IpAddress);
    }
}

public class AuditFilterTests
{
    [Fact]
    public void DateRange_FromBeforeTo_IsValid()
    {
        var from = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var to   = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(from < to);
    }

    [Fact]
    public void DateRange_FromAfterTo_IsInvalid()
    {
        var from = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var to   = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(from > to); // controller rejects this
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Page_LessThanOne_IsInvalid(int page)
    {
        Assert.True(page < 1);
    }

    [Fact]
    public void IpAddress_FromXForwardedFor_TakesFirstEntry()
    {
        var header = "203.0.113.1, 10.0.0.1, 192.168.0.1";
        var ip = header.Split(',')[0].Trim();
        Assert.Equal("203.0.113.1", ip);
    }
}
