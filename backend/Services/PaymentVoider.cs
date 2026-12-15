using Coeurva.Api.Entities;
using Coeurva.Api.Models;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

public enum VoidPaymentOutcome { Voided, NotFound }

public sealed record VoidPaymentResult(VoidPaymentOutcome Outcome, Guid? InvoiceId = null, decimal Amount = 0m, string? InvoiceStatus = null);

public interface IPaymentVoider
{
    /// <summary>Soft-deletes a payment, restores the invoice balance/status and posts a reversing journal entry — one transaction.</summary>
    Task<VoidPaymentResult> VoidAsync(NpgsqlTransaction tx, Guid tenantId, Guid paymentId, Guid userId, CancellationToken cancellationToken = default);
}

public sealed class PaymentVoider(ILedgerService ledgerService) : IPaymentVoider
{
    public async Task<VoidPaymentResult> VoidAsync(
        NpgsqlTransaction tx, Guid tenantId, Guid paymentId, Guid userId, CancellationToken cancellationToken = default)
    {
        var conn = tx.Connection!;

        var payment = await conn.QuerySingleOrDefaultAsync<Payment>(
            new CommandDefinition(
                "SELECT * FROM payments WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false FOR UPDATE",
                new { Id = paymentId, TenantId = tenantId }, tx, cancellationToken: cancellationToken));
        if (payment is null) return new VoidPaymentResult(VoidPaymentOutcome.NotFound);

        string? newStatus = null;
        if (payment.InvoiceId is { } invoiceId)
        {
            var invoice = await conn.QuerySingleOrDefaultAsync<Invoice>(
                new CommandDefinition(
                    "SELECT * FROM invoices WHERE id = @Id AND tenant_id = @TenantId FOR UPDATE",
                    new { Id = invoiceId, TenantId = tenantId }, tx, cancellationToken: cancellationToken));

            if (invoice is not null)
            {
                newStatus = PaymentVoidRules.StatusAfterVoid(invoice.Status, invoice.DueDate, DateTimeOffset.UtcNow);
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        UPDATE invoices
                        SET amount_paid = GREATEST(0, amount_paid - @Amount),
                            outstanding_balance = outstanding_balance + @Amount,
                            status = @Status,
                            paid_at = CASE WHEN @Status <> 'paid' THEN NULL ELSE paid_at END,
                            updated_at = NOW()
                        WHERE id = @Id
                        """,
                        new { Id = invoice.Id, payment.Amount, Status = newStatus }, tx, cancellationToken: cancellationToken));

                if (newStatus != invoice.Status)
                    await InvoiceStatusHistoryRecorder.RecordAsync(conn, tx, invoice.Id, invoice.Status, newStatus, userId, cancellationToken);
            }
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE payments SET is_deleted = true, deleted_at = NOW(), updated_at = NOW() WHERE id = @Id",
                new { Id = paymentId }, tx, cancellationToken: cancellationToken));

        await PostReversalAsync(conn, tx, tenantId, paymentId, userId, payment.ReferenceNumber, cancellationToken);

        return new VoidPaymentResult(VoidPaymentOutcome.Voided, payment.InvoiceId, payment.Amount, newStatus);
    }

    /// <summary>Mirror image of the original auto-journal (debits ↔ credits); the original entry is left intact for the audit trail.</summary>
    private async Task PostReversalAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId, Guid paymentId, Guid userId, string reference, CancellationToken ct)
    {
        var alreadyReversed = await conn.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                """
                SELECT EXISTS (SELECT 1 FROM journal_entries
                               WHERE tenant_id = @TenantId AND reference_type = 'payment_reversal' AND reference_id = @Id AND is_deleted = false)
                """,
                new { TenantId = tenantId, Id = paymentId }, tx, cancellationToken: ct));
        if (alreadyReversed) return;

        var original = await conn.QuerySingleOrDefaultAsync<(Guid Id, DateTime EntryDate, Guid? SubAccountId)?>(
            new CommandDefinition(
                """
                SELECT id, entry_date, sub_account_id FROM journal_entries
                WHERE tenant_id = @TenantId AND reference_type = 'payment' AND reference_id = @Id AND is_deleted = false
                ORDER BY created_at LIMIT 1
                """,
                new { TenantId = tenantId, Id = paymentId }, tx, cancellationToken: ct));
        if (original is null) return;

        var lines = (await conn.QueryAsync<(Guid AccountId, long Debit, long Credit)>(
            new CommandDefinition(
                """
                SELECT chart_of_account_id AS AccountId, debit_amount AS Debit, credit_amount AS Credit
                FROM journal_entry_lines WHERE journal_entry_id = @Id AND is_deleted = false
                """,
                new { Id = original.Value.Id }, tx, cancellationToken: ct))).ToList();
        if (lines.Count == 0) return;

        await ledgerService.PostJournalEntryAsync(new JournalEntryInput(
            TenantId: tenantId,
            CreatedBy: userId,
            EntryDate: DateOnly.FromDateTime(DateTime.UtcNow),
            Description: $"Reversal of payment {reference}",
            ReferenceType: "payment_reversal",
            ReferenceId: paymentId,
            SubAccountId: original.Value.SubAccountId,
            Lines: lines.Select(l => new JournalEntryLineInput(l.AccountId, l.Credit, l.Debit, $"Reversal — {reference}")).ToList(),
            IsAutoGenerated: true), tx);
    }
}
