using System.Text.Json;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services.Payments;

public sealed record GatewayConfig(string Provider, bool IsEnabled, bool Sandbox, string? ApiKeyLast4, GatewayCredentials? Credentials);

public interface IGatewayCredentialStore
{
    Task<GatewayConfig?> GetAsync(Guid tenantId, string provider, CancellationToken ct = default);
    Task<IReadOnlyList<GatewayConfig>> ListAsync(Guid tenantId, CancellationToken ct = default);
    Task SaveAsync(Guid tenantId, string provider, GatewayCredentials credentials, bool enabled, CancellationToken ct = default);
    /// <summary>Disables the gateway and wipes its stored secrets. Rows are never hard-deleted.</summary>
    Task DisconnectAsync(Guid tenantId, string provider, CancellationToken ct = default);
}

/// <summary>Per-business gateway secrets, encrypted at rest. Never returned to the browser.</summary>
public sealed class GatewayCredentialStore(DapperContext dapperContext, IEncryptionService encryption) : IGatewayCredentialStore
{
    private sealed record Row(string Provider, bool IsEnabled, string CredentialsEncrypted);
    private sealed record Payload(string ApiKey, string? Salt, bool Sandbox);

    private GatewayConfig Map(Row r)
    {
        if (string.IsNullOrEmpty(r.CredentialsEncrypted))
            return new GatewayConfig(r.Provider, false, false, null, null);

        var p = JsonSerializer.Deserialize<Payload>(encryption.Decrypt(r.CredentialsEncrypted))!;
        var last4 = p.ApiKey.Length >= 4 ? p.ApiKey[^4..] : null;
        return new GatewayConfig(r.Provider, r.IsEnabled, p.Sandbox, last4, new GatewayCredentials(p.ApiKey, p.Salt, p.Sandbox));
    }

    public async Task<GatewayConfig?> GetAsync(Guid tenantId, string provider, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            "SELECT provider, is_enabled, credentials_encrypted FROM tenant_payment_gateways WHERE tenant_id = @t AND provider = @p",
            new { t = tenantId, p = provider }, cancellationToken: ct));
        return row is null ? null : Map(row);
    }

    public async Task<IReadOnlyList<GatewayConfig>> ListAsync(Guid tenantId, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<Row>(new CommandDefinition(
            "SELECT provider, is_enabled, credentials_encrypted FROM tenant_payment_gateways WHERE tenant_id = @t ORDER BY provider",
            new { t = tenantId }, cancellationToken: ct));
        return rows.Select(Map).ToList();
    }

    public async Task SaveAsync(Guid tenantId, string provider, GatewayCredentials credentials, bool enabled, CancellationToken ct = default)
    {
        var encrypted = encryption.Encrypt(JsonSerializer.Serialize(new Payload(credentials.ApiKey, credentials.Salt, credentials.Sandbox)));
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO tenant_payment_gateways (id, tenant_id, provider, credentials_encrypted, is_enabled, created_at, updated_at)
            VALUES (gen_random_uuid(), @t, @p, @c, @e, NOW(), NOW())
            ON CONFLICT (tenant_id, provider)
            DO UPDATE SET credentials_encrypted = EXCLUDED.credentials_encrypted, is_enabled = EXCLUDED.is_enabled, updated_at = NOW()
            """,
            new { t = tenantId, p = provider, c = encrypted, e = enabled }, cancellationToken: ct));
    }

    public async Task DisconnectAsync(Guid tenantId, string provider, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE tenant_payment_gateways SET is_enabled = false, credentials_encrypted = '', updated_at = NOW() WHERE tenant_id = @t AND provider = @p",
            new { t = tenantId, p = provider }, cancellationToken: ct));
    }
}
