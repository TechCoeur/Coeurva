using Coeurva.Api.Entities;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

public sealed record RecordPaymentCommand(
    Guid InvoiceId,
    decimal Amount,
    string PaymentType,          // "online" | "offline"
    string Method,               // cash | cheque | bank_transfer | gcash | maya | card | ...
    DateTimeOffset PaidAt,
    string? ReferenceNumber = null,
    string? Notes = null,
    Guid? RecordedBy = null,
    string? Provider = null,
    string? ProviderPaymentId = null);

public enum RecordPaymentOutcome { Recorded, InvoiceNotFound, NotPayable, InvalidAmount, Duplicate }

public sealed record RecordPaymentResult(
    RecordPaymentOutcome Outcome,
    Guid? PaymentId = null,
    string? InvoiceStatus = null,
    decimal AmountPaid = 0m,
    decimal OutstandingBalance = 0m,
    string? Error = null);

/// <summary>
/// Single place that turns "money arrived for an invoice" into: payment row,
/// invoice balance/status update, status history, and the DR Cash / CR AR journal.
/// Shared by the manual offline endpoint (CRVA-80) and the PayMongo webhook (CRVA-79)
/// so both paths post identical books. Runs inside the caller's transaction.
/// </summary>
public interface IPaymentRecorder
{
    Task<RecordPaymentResult> RecordAsync(
        NpgsqlTransaction tx, RecordPaymentCommand command, CancellationToken cancellationToken = default);
}

public sealed class PaymentRecorder(IAutoJournalService autoJournalService) : IPaymentRecorder
{
    private static readonly string[] PayableStatuses = ["sent", "viewed", "overdue"];

    public async Task<RecordPaymentResult> RecordAsync(
        NpgsqlTransaction tx, RecordPaymentCommand command, CancellationToken cancellationToken = default)
    {
        var conn = tx.Connection!;

        // Lock the invoice so concurrent payments/webhook retries serialize on its balance.
        var invoice = await conn.QuerySingleOrDefaultAsync<Invoice>(
            new CommandDefinition(
                "SELECT * FROM invoices WHERE id = @Id AND is_deleted = false FOR UPDATE",
                new { Id = command.InvoiceId }, tx, cancellationToken: cancellationToken));

        if (invoice is null)
            return new RecordPaymentResult(RecordPaymentOutcome.InvoiceNotFound, Error: "Invoice not found.");

        if (command.ProviderPaymentId is not null)
        {
            var existing = await conn.ExecuteScalarAsync<Guid?>(
                new CommandDefinition(
                    "SELECT id FROM payments WHERE provider = @Provider AND provider_payment_id = @Pid",
                    new { command.Provider, Pid = command.ProviderPaymentId }, tx, cancellationToken: cancellationToken));
            if (existing is not null)
                return new RecordPaymentResult(
                    RecordPaymentOutcome.Duplicate, existing, invoice.Status, invoice.AmountPaid, invoice.OutstandingBalance);
        }

        if (!PayableStatuses.Contains(invoice.Status))
            return new RecordPaymentResult(
                RecordPaymentOutcome.NotPayable, InvoiceStatus: invoice.Status,
                Error: $"Invoice is '{invoice.Status}' and cannot receive payments.");

        if (command.Amount <= 0)
            return new RecordPaymentResult(
                RecordPaymentOutcome.InvalidAmount, InvoiceStatus: invoice.Status, Error: "Amount must be greater than zero.");

        if (command.Amount > invoice.OutstandingBalance)
            return new RecordPaymentResult(
                RecordPaymentOutcome.InvalidAmount, InvoiceStatus: invoice.Status,
                OutstandingBalance: invoice.OutstandingBalance,
                Error: $"Amount cannot exceed the outstanding balance of {invoice.OutstandingBalance:N2}.");

        var paymentId = Guid.NewGuid();
        var reference = string.IsNullOrWhiteSpace(command.ReferenceNumber)
            ? $"PAY-{invoice.InvoiceNumber}-{paymentId.ToString("N")[..6].ToUpperInvariant()}"
            : command.ReferenceNumber.Trim();

        // Savepoint so a unique-violation from a concurrent duplicate delivery (CRVA-88) doesn't abort the caller's transaction.
        const string savepoint = "payment_insert";
        await conn.ExecuteAsync(new CommandDefinition($"SAVEPOINT {savepoint}", transaction: tx, cancellationToken: cancellationToken));
        try
        {
            await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO payments
                    (id, tenant_id, sub_account_id, reference_number, amount, paid_at, invoice_id,
                     fx_rate, foreign_amount, payment_type, method, notes, currency,
                     provider, provider_payment_id, recorded_by, is_deleted, created_at, updated_at)
                VALUES
                    (@Id, @TenantId, @SubAccountId, @Reference, @Amount, @PaidAt, @InvoiceId,
                     1, 0, @PaymentType, @Method, @Notes, @Currency,
                     @Provider, @ProviderPaymentId, @RecordedBy, false, NOW(), NOW())
                """,
                new
                {
                    Id = paymentId,
                    invoice.TenantId,
                    invoice.SubAccountId,
                    Reference = reference,
                    command.Amount,
                    command.PaidAt,
                    InvoiceId = invoice.Id,
                    command.PaymentType,
                    command.Method,
                    command.Notes,
                    invoice.Currency,
                    command.Provider,
                    command.ProviderPaymentId,
                    command.RecordedBy,
                }, tx, cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition($"RELEASE SAVEPOINT {savepoint}", transaction: tx, cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && command.ProviderPaymentId is not null)
        {
            await conn.ExecuteAsync(new CommandDefinition($"ROLLBACK TO SAVEPOINT {savepoint}", transaction: tx, cancellationToken: cancellationToken));
            var winner = await conn.ExecuteScalarAsync<Guid?>(
                new CommandDefinition(
                    "SELECT id FROM payments WHERE provider = @Provider AND provider_payment_id = @Pid",
                    new { command.Provider, Pid = command.ProviderPaymentId }, tx, cancellationToken: cancellationToken));
            return new RecordPaymentResult(
                RecordPaymentOutcome.Duplicate, winner, invoice.Status, invoice.AmountPaid, invoice.OutstandingBalance);
        }

        var newOutstanding = invoice.OutstandingBalance - command.Amount;
        var fullyPaid = newOutstanding == 0m;
        var newStatus = fullyPaid ? "paid" : invoice.Status;

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE invoices
                SET amount_paid = amount_paid + @Amount,
                    outstanding_balance = outstanding_balance - @Amount,
                    status = @Status,
                    paid_at = CASE WHEN @FullyPaid THEN NOW() ELSE paid_at END,
                    updated_at = NOW()
                WHERE id = @Id
                """,
                new { Id = invoice.Id, command.Amount, Status = newStatus, FullyPaid = fullyPaid },
                tx, cancellationToken: cancellationToken));

        if (fullyPaid)
            await InvoiceStatusHistoryRecorder.RecordAsync(
                conn, tx, invoice.Id, invoice.Status, "paid", command.RecordedBy, cancellationToken);

        // Journal createdBy is a nullable audit column; system-originated (webhook) payments fall back to the invoice author.
        await autoJournalService.GeneratePaymentJournalAsync(
            paymentId, command.RecordedBy ?? invoice.CreatedBy ?? Guid.Empty, tx);

        return new RecordPaymentResult(
            RecordPaymentOutcome.Recorded, paymentId, newStatus,
            invoice.AmountPaid + command.Amount, newOutstanding);
    }
}
