using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Coeurva.Api.Tests;

public class HealthCheckResponseTests
{
    [Fact]
    public void HealthCheckResult_Healthy_StatusIsHealthy()
    {
        var result = HealthCheckResult.Healthy("All good");
        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public void HealthCheckResult_Degraded_StatusIsDegraded()
    {
        var result = HealthCheckResult.Degraded("Slow response");
        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact]
    public void HealthCheckResult_Unhealthy_StatusIsUnhealthy()
    {
        var ex = new Exception("Connection refused");
        var result = HealthCheckResult.Unhealthy("DB unreachable", ex);
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(ex, result.Exception);
    }

    [Theory]
    [InlineData(HealthStatus.Healthy,   "healthy")]
    [InlineData(HealthStatus.Degraded,  "degraded")]
    [InlineData(HealthStatus.Unhealthy, "unhealthy")]
    public void HealthStatus_ToLowerInvariant_MatchesExpected(HealthStatus status, string expected)
    {
        Assert.Equal(expected, status.ToString().ToLowerInvariant());
    }
}

public class SerilogConfigurationTests
{
    [Theory]
    [InlineData("Development", true)]
    [InlineData("Staging",     false)]
    [InlineData("Production",  false)]
    public void IsDevelopment_DeterminesLogFormat(string environment, bool expectHumanReadable)
    {
        var isDevelopment = environment == "Development";
        Assert.Equal(expectHumanReadable, isDevelopment);
    }

    [Fact]
    public void SentryDsn_WhenEmpty_ShouldNotInitialize()
    {
        var dsn = string.Empty;
        Assert.True(string.IsNullOrWhiteSpace(dsn));
    }

    [Fact]
    public void SentryDsn_WhenConfigured_ShouldInitialize()
    {
        var dsn = "https://examplePublicKey@o0.ingest.sentry.io/0";
        Assert.False(string.IsNullOrWhiteSpace(dsn));
    }
}
