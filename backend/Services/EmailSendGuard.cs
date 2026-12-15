using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

/// <summary>
/// Suppresses accidental duplicate outbound emails (CRVA-91): a double-click or retried request for the same
/// (tenant, type, entity, recipient) inside a short window sends once. A deliberate resend passes <c>force</c>.
/// Backed by <c>email_log</c>, which keeps the most recent send per key.
/// </summary>
public interface IEmailSendGuard
{
    /// <summary>True when the caller may send now (and the send is recorded); false when an identical email went out inside <paramref name="window"/>.</summary>
    Task<bool> TryClaimAsync(Guid tenantId, string type, string entityId, string recipient, TimeSpan window, bool force = false, CancellationToken ct = default);

    /// <summary>Forget a claim whose send failed, so the retry isn't mistaken for a duplicate.</summary>
    Task ReleaseAsync(Guid tenantId, string type, string entityId, string recipient, CancellationToken ct = default);
}

public static class EmailTypes
{
    public const string InvoiceDelivery = "invoice_delivery";
    public const string TeamInvite = "team_invite";
}

public sealed class EmailSendGuard(DapperContext dapperContext) : IEmailSendGuard
{
    /// <summary>Default window for "accidental duplicate" (double-click / immediate client retry).</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(60);

    public async Task<bool> TryClaimAsync(Guid tenantId, string type, string entityId, string recipient, TimeSpan window, bool force = false, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        var claimed = await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
            """
            INSERT INTO email_log (tenant_id, type, entity_id, recipient, sent_at)
            VALUES (@TenantId, @Type, @EntityId, @Recipient, NOW())
            ON CONFLICT (tenant_id, type, entity_id, recipient) DO UPDATE SET sent_at = NOW()
            WHERE @Force OR email_log.sent_at < NOW() - make_interval(secs => @WindowSeconds)
            RETURNING 1
            """,
            new { TenantId = tenantId, Type = type, EntityId = entityId, Recipient = recipient.Trim().ToLowerInvariant(), Force = force, WindowSeconds = window.TotalSeconds },
            cancellationToken: ct));
        return claimed is not null;
    }

    public async Task ReleaseAsync(Guid tenantId, string type, string entityId, string recipient, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM email_log WHERE tenant_id = @TenantId AND type = @Type AND entity_id = @EntityId AND recipient = @Recipient",
            new { TenantId = tenantId, Type = type, EntityId = entityId, Recipient = recipient.Trim().ToLowerInvariant() },
            cancellationToken: ct));
    }
}
