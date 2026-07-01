using Dapper;
using Npgsql;

namespace Coeurva.Api.Services;

/// <summary>
/// Inserts an audit row into invoice_status_history. Shared by every code path
/// that transitions an invoice's status (send, viewed, overdue sweep, payment webhook).
/// </summary>
public static class InvoiceStatusHistoryRecorder
{
    public static Task RecordAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid invoiceId,
        string oldStatus,
        string newStatus,
        Guid? changedBy,
        CancellationToken cancellationToken = default) =>
        connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO invoice_status_history (id, invoice_id, old_status, new_status, changed_at, changed_by)
                VALUES (gen_random_uuid(), @InvoiceId, @OldStatus, @NewStatus, NOW(), @ChangedBy)
                """,
                new { InvoiceId = invoiceId, OldStatus = oldStatus, NewStatus = newStatus, ChangedBy = changedBy },
                transaction, cancellationToken: cancellationToken));
}
