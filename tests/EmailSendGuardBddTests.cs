using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Dedupe outbound emails (CRVA-91) — DB-backed guard (skipped without TEST_DATABASE_URL).
///   Scenario: Rapid duplicate send requests for the same invoice/recipient send one email
///   Scenario: An explicit resend still works
///   Scenario: A failed send releases the claim
/// </summary>
public class EmailSendGuardBddTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    private static EmailSendGuard BuildGuard() =>
        new(new DapperContext(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString ?? "Host=localhost;Database=unused" })
            .Build()));

    [SkippableFact]
    public async Task DuplicateWithinWindow_IsDropped_ExplicitResendAndReleaseStillWork()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid().ToString();
        await conn.ExecuteAsync("INSERT INTO tenants (id, name, slug, created_at, updated_at) VALUES (@t, 'Acme', @s, now(), now())",
            new { t = tenantId, s = $"mail-{tenantId:N}" });

        try
        {
            var guard = BuildGuard();
            var window = TimeSpan.FromSeconds(60);

            Assert.True(await guard.TryClaimAsync(tenantId, EmailTypes.InvoiceDelivery, invoiceId, "Client@Example.com", window));
            Assert.False(await guard.TryClaimAsync(tenantId, EmailTypes.InvoiceDelivery, invoiceId, "client@example.com", window)); // double-click
            Assert.True(await guard.TryClaimAsync(tenantId, EmailTypes.InvoiceDelivery, invoiceId, "client@example.com", window, force: true)); // explicit resend

            await guard.ReleaseAsync(tenantId, EmailTypes.InvoiceDelivery, invoiceId, "client@example.com"); // send failed
            Assert.True(await guard.TryClaimAsync(tenantId, EmailTypes.InvoiceDelivery, invoiceId, "client@example.com", window));

            // Concurrent duplicates: exactly one wins.
            var racers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
                guard.TryClaimAsync(tenantId, EmailTypes.TeamInvite, tenantId.ToString(), "new@example.com", window)));
            Assert.Equal(1, racers.Count(r => r));
        }
        finally
        {
            await conn.ExecuteAsync("DELETE FROM email_log WHERE tenant_id = @t; DELETE FROM tenants WHERE id = @t;", new { t = tenantId });
        }
    }
}
