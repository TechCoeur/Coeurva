using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("general-ledger")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class GeneralLedgerController(
    DapperContext dapperContext,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] Guid    accountId,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo   = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        using var conn = dapperContext.CreateConnection();

        var account = await conn.QuerySingleOrDefaultAsync(
            """
            SELECT id, account_code AS AccountCode, account_name AS AccountName, account_type AS AccountType
            FROM chart_of_accounts
            WHERE id = @AccountId AND tenant_id = @TenantId AND is_deleted = false
            """,
            new { AccountId = accountId, TenantId = tenantId });

        if (account is null) return NotFound();

        var dateFromVal = dateFrom?.ToDateTime(TimeOnly.MinValue);
        var dateToVal   = dateTo?.ToDateTime(new TimeOnly(23, 59, 59));

        var entries = await conn.QueryAsync(
            """
            SELECT
                je.id            AS Id,
                je.entry_number  AS EntryNumber,
                je.entry_date    AS EntryDate,
                je.description   AS Description,
                jel.debit_amount  AS DebitAmount,
                jel.credit_amount AS CreditAmount
            FROM journal_entry_lines jel
            JOIN journal_entries je ON je.id = jel.journal_entry_id
            WHERE jel.account_id = @AccountId
              AND je.tenant_id   = @TenantId
              AND je.is_posted   = true
              AND je.is_deleted  = false
              AND jel.is_deleted = false
              AND (@DateFrom IS NULL OR je.entry_date >= @DateFrom)
              AND (@DateTo   IS NULL OR je.entry_date <= @DateTo)
            ORDER BY je.entry_date ASC, je.created_at ASC
            """,
            new
            {
                AccountId = accountId,
                TenantId  = tenantId,
                DateFrom  = (object?)dateFromVal ?? DBNull.Value,
                DateTo    = (object?)dateToVal   ?? DBNull.Value,
            });

        return Ok(new
        {
            AccountId   = account.id,
            AccountCode = account.AccountCode,
            AccountName = account.AccountName,
            AccountType = account.AccountType,
            Entries     = entries
        });
    }
}
