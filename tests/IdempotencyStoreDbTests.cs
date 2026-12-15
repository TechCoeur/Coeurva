using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Idempotency keys (CRVA-87) — the real SQL of <see cref="IdempotencyStore"/> against Postgres.
///   Scenario: Concurrent claims for one key admit exactly one
///   Scenario: A finished request replays; a different payload under the same key is a mismatch
///   Scenario: A released claim can be re-claimed; an abandoned (stale) claim can be taken over
/// </summary>
public class IdempotencyStoreDbTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL") ?? Environment.GetEnvironmentVariable("DATABASE_URL");

    private static IdempotencyStore BuildStore() =>
        new(new DapperContext(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build()));

    [SkippableFact]
    public async Task Store_ClaimReplayMismatchReleaseAndStaleTakeover()
    {
        Skip.If(string.IsNullOrWhiteSpace(ConnectionString), "No database configured — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = Guid.NewGuid();
        await conn.ExecuteAsync("INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@t, 'Idem', @s, now(), now())",
            new { t = tenantId, s = $"idem-{tenantId:N}" });

        try
        {
            var store = BuildStore();
            const string endpoint = "POST api/invoices";
            var ct = CancellationToken.None;

            // Concurrent claims: exactly one wins, the rest see an in-flight duplicate.
            var claims = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
                store.TryClaimAsync(tenantId, "k1", endpoint, "hash-a", ct)));
            Assert.Equal(1, claims.Count(c => c.Outcome == IdempotencyClaimOutcome.Claimed));
            Assert.All(claims.Where(c => c.Outcome != IdempotencyClaimOutcome.Claimed),
                c => Assert.Equal(IdempotencyClaimOutcome.InFlight, c.Outcome));

            // Complete → replay returns the stored response; a different payload is a mismatch.
            await store.CompleteAsync(tenantId, "k1", endpoint, 201, "{\"id\":1}", ct);
            var replay = await store.TryClaimAsync(tenantId, "k1", endpoint, "hash-a", ct);
            Assert.Equal(IdempotencyClaimOutcome.Replay, replay.Outcome);
            Assert.Equal(201, replay.ResponseStatus);
            Assert.Equal("{\"id\":1}", replay.ResponseBody);
            Assert.Equal(IdempotencyClaimOutcome.Mismatch,
                (await store.TryClaimAsync(tenantId, "k1", endpoint, "hash-b", ct)).Outcome);

            // Same key on another endpoint is independent.
            Assert.Equal(IdempotencyClaimOutcome.Claimed,
                (await store.TryClaimAsync(tenantId, "k1", "POST api/payments", "hash-a", ct)).Outcome);

            // Release → the same key can be claimed again.
            Assert.Equal(IdempotencyClaimOutcome.Claimed, (await store.TryClaimAsync(tenantId, "k2", endpoint, "h", ct)).Outcome);
            await store.ReleaseAsync(tenantId, "k2", endpoint, ct);
            Assert.Equal(IdempotencyClaimOutcome.Claimed, (await store.TryClaimAsync(tenantId, "k2", endpoint, "h", ct)).Outcome);

            // A claim abandoned by a crashed request (older than the stale window) can be taken over.
            await store.TryClaimAsync(tenantId, "k3", endpoint, "h", ct);
            await conn.ExecuteAsync("UPDATE idempotency_keys SET created_at = NOW() - INTERVAL '10 minutes' WHERE tenant_id = @t AND \"key\" = 'k3'", new { t = tenantId });
            Assert.Equal(IdempotencyClaimOutcome.Claimed, (await store.TryClaimAsync(tenantId, "k3", endpoint, "h", ct)).Outcome);
        }
        finally
        {
            await conn.ExecuteAsync("DELETE FROM idempotency_keys WHERE tenant_id = @t; DELETE FROM tenants WHERE id = @t;", new { t = tenantId });
        }
    }
}
