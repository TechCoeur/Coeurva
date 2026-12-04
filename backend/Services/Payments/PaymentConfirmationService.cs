using Coeurva.Api.Infrastructure;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services.Payments;

public sealed record PaymentAttempt(Guid Id, Guid TenantId, Guid InvoiceId, string Provider, string ProviderPaymentId, string Status);

public enum ConfirmOutcome { NoCredentials, StillPending, Failed, Recorded, AlreadyRecorded, NotApplied }

public interface IPaymentConfirmationService
{
    Task<PaymentAttempt?> FindAttemptAsync(Guid tenantId, string provider, IEnumerable<string> references, CancellationToken ct = default);
    Task<PaymentAttempt?> LatestPendingForInvoiceAsync(Guid invoiceId, CancellationToken ct = default);
    Task<ConfirmOutcome> ConfirmAsync(PaymentAttempt attempt, CancellationToken ct = default);
}

/// <summary>
/// Turns "the gateway might have been paid" into books. Asks the gateway (with the business's own
/// credentials) for the real state — webhook content is never trusted for money — then records
/// the payment through PaymentRecorder, idempotent on (provider, provider_payment_id).
/// </summary>
public sealed class PaymentConfirmationService(
    DapperContext dapperContext,
    IPaymentProviderRegistry registry,
    IGatewayCredentialStore credentialStore,
    IPaymentRecorder recorder,
    ILogger<PaymentConfirmationService> logger) : IPaymentConfirmationService
{
    private const string AttemptColumns = "id, tenant_id, invoice_id, provider, provider_payment_id, status";

    public async Task<PaymentAttempt?> FindAttemptAsync(
        Guid tenantId, string provider, IEnumerable<string> references, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        foreach (var reference in references)
        {
            var byProviderId = await conn.QuerySingleOrDefaultAsync<PaymentAttempt>(new CommandDefinition(
                $"SELECT {AttemptColumns} FROM payment_attempts WHERE tenant_id = @t AND provider = @p AND provider_payment_id = @r",
                new { t = tenantId, p = provider, r = reference }, cancellationToken: ct));
            if (byProviderId is not null) return byProviderId;

            // Our own reference is the invoice id.
            if (Guid.TryParse(reference, out var invoiceId))
            {
                var byInvoice = await conn.QuerySingleOrDefaultAsync<PaymentAttempt>(new CommandDefinition(
                    $"SELECT {AttemptColumns} FROM payment_attempts WHERE tenant_id = @t AND provider = @p AND invoice_id = @i ORDER BY created_at DESC LIMIT 1",
                    new { t = tenantId, p = provider, i = invoiceId }, cancellationToken: ct));
                if (byInvoice is not null) return byInvoice;
            }
        }
        return null;
    }

    public async Task<PaymentAttempt?> LatestPendingForInvoiceAsync(Guid invoiceId, CancellationToken ct = default)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.QuerySingleOrDefaultAsync<PaymentAttempt>(new CommandDefinition(
            $"SELECT {AttemptColumns} FROM payment_attempts WHERE invoice_id = @i AND status = 'pending' ORDER BY created_at DESC LIMIT 1",
            new { i = invoiceId }, cancellationToken: ct));
    }

    public async Task<ConfirmOutcome> ConfirmAsync(PaymentAttempt attempt, CancellationToken ct = default)
    {
        var provider = registry.Find(attempt.Provider);
        var config = await credentialStore.GetAsync(attempt.TenantId, attempt.Provider, ct);
        if (provider is null || config?.Credentials is null) return ConfirmOutcome.NoCredentials;

        var status = await provider.GetStatusAsync(config.Credentials, attempt.ProviderPaymentId, ct);

        switch (status.State)
        {
            case ProviderPaymentState.Pending:
                return ConfirmOutcome.StillPending;

            case ProviderPaymentState.Failed or ProviderPaymentState.Expired or ProviderPaymentState.Cancelled:
                await SetAttemptStatusAsync(attempt.Id, status.State.ToString().ToLowerInvariant(), ct);
                return ConfirmOutcome.Failed;
        }

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var result = await recorder.RecordAsync(
            tx,
            new RecordPaymentCommand(
                attempt.InvoiceId, status.AmountPaid, "online", attempt.Provider, DateTimeOffset.UtcNow,
                ReferenceNumber: status.ProviderPaymentId, Provider: attempt.Provider, ProviderPaymentId: status.ProviderPaymentId ?? attempt.ProviderPaymentId),
            ct);

        if (result.Outcome is RecordPaymentOutcome.Recorded or RecordPaymentOutcome.Duplicate)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "UPDATE payment_attempts SET status = 'paid', updated_at = NOW() WHERE id = @id",
                new { id = attempt.Id }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return result.Outcome == RecordPaymentOutcome.Recorded ? ConfirmOutcome.Recorded : ConfirmOutcome.AlreadyRecorded;
        }

        // Paid at the gateway but the books can't take it (invoice gone/already settled/amount no longer fits).
        // Leave the attempt untouched and surface loudly — this needs a human.
        await tx.RollbackAsync(ct);
        logger.LogError(
            "{Provider} payment {PaymentId} for invoice {InvoiceId} was paid at the gateway but not applied: {Outcome} {Error}",
            attempt.Provider, attempt.ProviderPaymentId, attempt.InvoiceId, result.Outcome, result.Error);
        return ConfirmOutcome.NotApplied;
    }

    private async Task SetAttemptStatusAsync(Guid id, string status, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE payment_attempts SET status = @s, updated_at = NOW() WHERE id = @id", new { id, s = status }, cancellationToken: ct));
    }
}
