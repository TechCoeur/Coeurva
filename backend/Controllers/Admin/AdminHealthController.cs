using System.Diagnostics;
using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record ServiceMetric(string Key, string Value, string? Status = null);
public record ServiceHealth(string Name, string Status, List<ServiceMetric> Metrics, DateTime CheckedAt);

public record HeartbeatData(
    double ApiLatencyP50Ms,
    double ApiLatencyP95Ms,
    double ApiErrorRate1H,
    int JobsRunning,
    int JobsPending,
    int JobsFailed24H,
    int JobsCompleted24H,
    int ActiveSessions,
    int ActiveTenants,
    double ApiRequestsPerMin);

public record DeploymentInfo(
    string Version,
    string CommitHash,
    string Branch,
    DateTime DeployedAt,
    string? DeployedBy,
    double Uptime30DPct,
    double ErrorRate1H);

public record IncidentRow(
    DateTime OccurredAt,
    string Service,
    string Severity,
    string Description,
    int? DurationMinutes,
    bool Resolved);

[ApiController]
[Route("api/admin/health")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminHealthController(
    DapperContext dapperContext,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : ControllerBase
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(2);

    [HttpGet]
    public async Task<IActionResult> GetHealth(CancellationToken cancellationToken)
    {
        var checkedAt = DateTime.UtcNow;

        var services = new List<ServiceHealth>
        {
            await CheckSupabaseAsync(checkedAt, cancellationToken),
            await CheckRenderAsync(checkedAt, cancellationToken),
            await CheckCloudflareAsync(checkedAt, cancellationToken),
            await CheckPayMongoAsync(checkedAt, cancellationToken),
            await CheckResendAsync(checkedAt, cancellationToken),
            await CheckAnthropicAsync(checkedAt, cancellationToken),
        };

        var overallStatus =
            services.Any(s => s.Status == "unreachable") ? "outage" :
            services.Any(s => s.Status == "degraded") ? "degraded" :
            "operational";

        var heartbeat = await BuildHeartbeatAsync(cancellationToken);
        var deployment = await BuildDeploymentInfoAsync(cancellationToken);
        var incidents = await GetIncidentsAsync(cancellationToken);

        var payload = new
        {
            CheckedAt = checkedAt,
            OverallStatus = overallStatus,
            Services = services,
            Heartbeat = heartbeat,
            Deployment = deployment,
            Incidents = incidents,
        };

        await SaveSnapshotAsync(checkedAt, payload, cancellationToken);

        return Ok(payload);
    }

    private async Task<ServiceHealth> CheckSupabaseAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(CheckTimeout);
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: cts.Token));
            sw.Stop();

            var status = sw.Elapsed.TotalMilliseconds < 500 ? "healthy" : "degraded";
            return new ServiceHealth("Supabase", status,
                [new ServiceMetric("Query latency", $"{sw.Elapsed.TotalMilliseconds:0}ms")], checkedAt);
        }
        catch (Exception)
        {
            return new ServiceHealth("Supabase", "unreachable",
                [new ServiceMetric("Query latency", "timeout")], checkedAt);
        }
    }

    private async Task<ServiceHealth> CheckRenderAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var baseUrl = configuration["RENDER_EXTERNAL_URL"]
                ?? $"{Request.Scheme}://{Request.Host}";

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(CheckTimeout);
            var client = httpClientFactory.CreateClient();
            var response = await client.GetAsync($"{baseUrl.TrimEnd('/')}/health", cts.Token);
            sw.Stop();

            var status = response.IsSuccessStatusCode ? "healthy" : "degraded";
            return new ServiceHealth("Render", status,
                [
                    new ServiceMetric("Self-ping", $"{(int)response.StatusCode}"),
                    new ServiceMetric("Latency", $"{sw.Elapsed.TotalMilliseconds:0}ms"),
                ], checkedAt);
        }
        catch (Exception)
        {
            return new ServiceHealth("Render", "unreachable",
                [new ServiceMetric("Self-ping", "timeout")], checkedAt);
        }
    }

    private async Task<ServiceHealth> CheckCloudflareAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(CheckTimeout);
            var client = httpClientFactory.CreateClient();
            var response = await client.GetAsync("https://coeurva.app", cts.Token);
            sw.Stop();

            var status = response.IsSuccessStatusCode && sw.Elapsed < CheckTimeout ? "healthy" : "degraded";
            return new ServiceHealth("Cloudflare Pages", status,
                [
                    new ServiceMetric("Status", $"{(int)response.StatusCode}"),
                    new ServiceMetric("Latency", $"{sw.Elapsed.TotalMilliseconds:0}ms"),
                ], checkedAt);
        }
        catch (Exception)
        {
            return new ServiceHealth("Cloudflare Pages", "unreachable",
                [new ServiceMetric("Status", "timeout")], checkedAt);
        }
    }

    private async Task<ServiceHealth> CheckPayMongoAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();
        var errorCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM public.app_errors WHERE source ILIKE '%paymongo%' AND occurred_at >= NOW() - INTERVAL '1 hour'",
                cancellationToken: cancellationToken));

        var status = errorCount == 0 ? "healthy" : errorCount < 5 ? "degraded" : "unreachable";
        return new ServiceHealth("PayMongo", status,
            [new ServiceMetric("Webhook errors (1h)", errorCount.ToString())], checkedAt);
    }

    private async Task<ServiceHealth> CheckResendAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();
        var errorCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM public.app_errors WHERE source ILIKE '%email%' AND occurred_at >= NOW() - INTERVAL '1 hour'",
                cancellationToken: cancellationToken));

        var status = errorCount == 0 ? "healthy" : errorCount < 5 ? "degraded" : "unreachable";
        return new ServiceHealth("Resend", status,
            [new ServiceMetric("Send errors (1h)", errorCount.ToString())], checkedAt);
    }

    private async Task<ServiceHealth> CheckAnthropicAsync(DateTime checkedAt, CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();
        var errorCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM public.app_errors WHERE source ILIKE '%anthropic%' AND occurred_at >= NOW() - INTERVAL '10 minutes'",
                cancellationToken: cancellationToken));

        var status = errorCount == 0 ? "healthy" : "degraded";
        return new ServiceHealth("Anthropic API", status,
            [new ServiceMetric("Errors (10m)", errorCount.ToString())], checkedAt);
    }

    private async Task<HeartbeatData> BuildHeartbeatAsync(CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();

        // No APM is wired up yet, so latency is sampled from repeated DB round-trips
        // as a proxy for platform responsiveness rather than true HTTP request timings.
        var samples = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: cancellationToken));
            sw.Stop();
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        var p50 = samples[samples.Count / 2];
        var p95 = samples[^1];

        using var multi = await conn.QueryMultipleAsync(
            new CommandDefinition(
                """
                SELECT COUNT(*)::int FROM public.background_job_log WHERE status = 'running';
                SELECT COUNT(*)::int FROM public.background_job_log WHERE status = 'running' AND started_at < NOW() - INTERVAL '10 minutes';
                SELECT COUNT(*)::int FROM public.background_job_log WHERE status = 'failed' AND started_at >= NOW() - INTERVAL '24 hours';
                SELECT COUNT(*)::int FROM public.background_job_log WHERE status = 'completed' AND started_at >= NOW() - INTERVAL '24 hours';
                SELECT COUNT(DISTINCT id)::int FROM auth.users WHERE last_sign_in_at >= NOW() - INTERVAL '15 minutes';
                SELECT COUNT(DISTINCT tu.tenant_id)::int
                FROM public.tenant_users tu
                JOIN auth.users au ON au.id = tu.user_id
                WHERE tu.is_active = true AND au.last_sign_in_at >= NOW() - INTERVAL '15 minutes';
                SELECT COUNT(*)::int FROM public.app_errors WHERE http_status IS NOT NULL AND occurred_at >= NOW() - INTERVAL '1 hour';
                SELECT COUNT(*)::int FROM public.audit_logs WHERE created_at >= NOW() - INTERVAL '5 minutes';
                """,
                cancellationToken: cancellationToken));

        var jobsRunning = await multi.ReadSingleAsync<int>();
        var jobsPending = await multi.ReadSingleAsync<int>();
        var jobsFailed24H = await multi.ReadSingleAsync<int>();
        var jobsCompleted24H = await multi.ReadSingleAsync<int>();
        var activeSessions = await multi.ReadSingleAsync<int>();
        var activeTenants = await multi.ReadSingleAsync<int>();
        var errorsLast1H = await multi.ReadSingleAsync<int>();
        var activityLast5Min = await multi.ReadSingleAsync<int>();

        var requestsPerMin = activityLast5Min / 5.0;
        var errorRate1H = requestsPerMin > 0
            ? Math.Round(errorsLast1H / (requestsPerMin * 60) * 100, 2)
            : 0;

        return new HeartbeatData(
            Math.Round(p50, 1),
            Math.Round(p95, 1),
            errorRate1H,
            jobsRunning,
            jobsPending,
            jobsFailed24H,
            jobsCompleted24H,
            activeSessions,
            activeTenants,
            Math.Round(requestsPerMin, 1));
    }

    private async Task<DeploymentInfo> BuildDeploymentInfoAsync(CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();

        var incidentMinutes30D = await conn.ExecuteScalarAsync<double?>(
            new CommandDefinition(
                """
                SELECT COALESCE(SUM(duration_minutes), 0)::float
                FROM public.platform_incidents
                WHERE occurred_at >= NOW() - INTERVAL '30 days'
                """,
                cancellationToken: cancellationToken)) ?? 0;

        var errorsLast1H = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM public.app_errors WHERE occurred_at >= NOW() - INTERVAL '1 hour'",
                cancellationToken: cancellationToken));

        var totalMinutes30D = 30 * 24 * 60;
        var uptimePct = Math.Round(100 - (incidentMinutes30D / totalMinutes30D * 100), 3);

        return new DeploymentInfo(
            Version: configuration["APP_VERSION"] ?? "dev",
            CommitHash: configuration["RENDER_GIT_COMMIT"]?[..Math.Min(7, configuration["RENDER_GIT_COMMIT"]!.Length)] ?? "unknown",
            Branch: configuration["RENDER_GIT_BRANCH"] ?? "unknown",
            DeployedAt: Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            DeployedBy: null,
            Uptime30DPct: uptimePct,
            ErrorRate1H: errorsLast1H);
    }

    private async Task<List<IncidentRow>> GetIncidentsAsync(CancellationToken cancellationToken)
    {
        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<(DateTime OccurredAt, string Service, string Severity, string Description, int? DurationMinutes, DateTime? ResolvedAt)>(
            new CommandDefinition(
                """
                SELECT occurred_at, service, severity, description, duration_minutes, resolved_at
                FROM public.platform_incidents
                ORDER BY occurred_at DESC
                LIMIT 20
                """,
                cancellationToken: cancellationToken));

        return rows.Select(r => new IncidentRow(
            r.OccurredAt, r.Service, r.Severity, r.Description, r.DurationMinutes, r.ResolvedAt is not null)).ToList();
    }

    private async Task SaveSnapshotAsync(DateTime checkedAt, object payload, CancellationToken cancellationToken)
    {
        try
        {
            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO health_snapshots (checked_at, payload) VALUES (@CheckedAt, @Payload::jsonb);
                    DELETE FROM health_snapshots
                    WHERE id <= COALESCE((SELECT id FROM health_snapshots ORDER BY id DESC OFFSET 1000 LIMIT 1), 0);
                    """,
                    new { CheckedAt = checkedAt, Payload = System.Text.Json.JsonSerializer.Serialize(payload) },
                    cancellationToken: cancellationToken));
        }
        catch
        {
            // Snapshot persistence is best-effort; the response above already has the data.
        }
    }
}
