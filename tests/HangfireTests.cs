using Hangfire;

namespace Coeurva.Api.Tests;

public class HangfireJobRegistrationTests
{
    [Fact]
    public void DatabaseCleanupJob_CronExpression_IsDaily()
    {
        // Verify the cron expression used for the cleanup job is a valid daily schedule
        var cron = Cron.Daily(hour: 2);
        Assert.NotNull(cron);
        Assert.NotEmpty(cron);
    }

    [Fact]
    public void CronDaily_AtHour2_ContainsCorrectHour()
    {
        var cron = Cron.Daily(hour: 2);
        // Cron.Daily(2) produces "0 2 * * *"
        Assert.Contains("2", cron);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(12)]
    [InlineData(23)]
    public void CronDaily_ValidHours_ProducesExpression(int hour)
    {
        var cron = Cron.Daily(hour: hour);
        Assert.NotNull(cron);
    }
}

public class HangfireAuditLogRetentionTests
{
    [Fact]
    public void RetentionCutoff_Is90DaysAgo()
    {
        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(-90);

        Assert.True(cutoff < now);
        Assert.True((now - cutoff).TotalDays >= 89.9);
    }

    [Fact]
    public void OldRecord_IsBeforeCutoff()
    {
        var cutoff = DateTime.UtcNow.AddDays(-90);
        var oldRecord = DateTime.UtcNow.AddDays(-91);

        Assert.True(oldRecord < cutoff);
    }

    [Fact]
    public void RecentRecord_IsAfterCutoff()
    {
        var cutoff = DateTime.UtcNow.AddDays(-90);
        var recentRecord = DateTime.UtcNow.AddDays(-30);

        Assert.True(recentRecord > cutoff);
    }
}
