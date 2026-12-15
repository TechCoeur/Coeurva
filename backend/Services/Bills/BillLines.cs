using Dapper;
using Npgsql;

namespace Coeurva.Api.Services.Bills;

/// <summary>Line items belong to a DRAFT bill and have no independent life: editing replaces the set inside the caller's transaction (approved bills are immutable, so no financial history is lost).</summary>
public static class BillLines
{
    public static async Task ReplaceAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId, Guid billId, IReadOnlyList<BillLineDraft> lines)
    {
        await conn.ExecuteAsync("DELETE FROM bill_line_items WHERE bill_id = @BillId AND tenant_id = @TenantId", new { BillId = billId, TenantId = tenantId }, tx);
        var order = 0;
        foreach (var l in lines)
            await conn.ExecuteAsync(
                "INSERT INTO bill_line_items (id, tenant_id, bill_id, description, account_code, amount, sort_order) VALUES (@Id, @TenantId, @BillId, @Description, @AccountCode, @Amount, @Order)",
                new { Id = Guid.NewGuid(), TenantId = tenantId, BillId = billId, l.Description, l.AccountCode, Amount = Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero), Order = order++ }, tx);
    }
}
