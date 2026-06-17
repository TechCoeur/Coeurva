using System.Globalization;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using CsvHelper;
using CsvHelper.Configuration;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

public record ImportRequest(
    string BankAccountName,
    string DateColumn,
    string DescriptionColumn,
    string AmountColumn,
    string? ReferenceColumn);

public record MatchRequest(
    Guid BankTransactionId,
    Guid JournalEntryId);

[ApiController]
[Route("api/reconciliation")]
[Authorize(Policy = Policies.AccountantOrAbove)]
public class ReconciliationController(
    DapperContext dapperContext,
    IReconciliationService reconciliationService,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpPost("import")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Import(
        [FromQuery] string bankAccountName,
        [FromQuery] string dateColumn,
        [FromQuery] string descriptionColumn,
        [FromQuery] string amountColumn,
        [FromQuery] string? referenceColumn,
        IFormFile file,
        CancellationToken ct)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        if (file.Length == 0)
            return BadRequest("CSV file is empty.");

        using var reader = new StreamReader(file.OpenReadStream());
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HeaderValidated = null,
            MissingFieldFound = null,
            TrimOptions = TrimOptions.Trim,
        };
        using var csv = new CsvReader(reader, config);

        await csv.ReadAsync();
        csv.ReadHeader();

        var imported = 0;
        var skipped = 0;

        using var conn = dapperContext.CreateConnection();

        while (await csv.ReadAsync())
        {
            var dateStr = csv.GetField(dateColumn);
            var descStr = csv.GetField(descriptionColumn) ?? "";
            var amountStr = csv.GetField(amountColumn);
            var refStr = referenceColumn != null ? csv.GetField(referenceColumn) : null;

            if (string.IsNullOrWhiteSpace(dateStr) || string.IsNullOrWhiteSpace(amountStr))
            {
                skipped++;
                continue;
            }

            if (!DateOnly.TryParse(dateStr, out var date))
            {
                skipped++;
                continue;
            }

            // Parse amount — support negative values and parentheses for debits
            var cleanAmount = amountStr.Trim().TrimStart('(').TrimEnd(')').Replace(",", "").Replace("$", "").Replace("₱", "");
            if (amountStr.Trim().StartsWith('(')) cleanAmount = "-" + cleanAmount;
            if (!decimal.TryParse(cleanAmount, NumberStyles.Any, CultureInfo.InvariantCulture, out var amountDecimal))
            {
                skipped++;
                continue;
            }

            // Store as integer centavos (×100)
            var amountCentavos = (long)Math.Round(amountDecimal * 100);
            var reference = string.IsNullOrWhiteSpace(refStr) ? null : refStr;

            // Skip exact duplicates
            var exists = await conn.ExecuteScalarAsync<bool>(
                """
                SELECT EXISTS(
                    SELECT 1 FROM bank_transactions
                    WHERE tenant_id = @TenantId
                      AND transaction_date = @Date
                      AND amount = @Amount
                      AND (@Reference IS NULL OR reference = @Reference)
                )
                """,
                new { TenantId = tenantId, Date = date, Amount = amountCentavos, Reference = reference });

            if (exists)
            {
                skipped++;
                continue;
            }

            await conn.ExecuteAsync(
                """
                INSERT INTO bank_transactions
                    (id, tenant_id, bank_account_name, transaction_date, description, amount, reference, is_reconciled, imported_at)
                VALUES
                    (@Id, @TenantId, @BankAccountName, @Date, @Description, @Amount, @Reference, false, NOW())
                """,
                new
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BankAccountName = bankAccountName,
                    Date = date,
                    Description = descStr,
                    Amount = amountCentavos,
                    Reference = reference
                });

            imported++;
        }

        return Ok(new { imported, skipped });
    }

    [HttpGet("unmatched")]
    public async Task<IActionResult> GetUnmatched(CancellationToken ct)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var (bankTransactions, journalLines) = await reconciliationService.GetUnmatchedAsync(tenantId, ct);
        return Ok(new { bankTransactions, journalLines });
    }

    [HttpGet("matches/{bankTransactionId:guid}")]
    public async Task<IActionResult> GetMatches(Guid bankTransactionId, CancellationToken ct)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var matches = await reconciliationService.FindMatchesAsync(bankTransactionId, tenantId, ct);
        return Ok(matches);
    }

    [HttpPost("match")]
    public async Task<IActionResult> ConfirmMatch([FromBody] MatchRequest req, CancellationToken ct)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        using var conn = dapperContext.CreateConnection();

        var rows = await conn.ExecuteAsync(
            """
            UPDATE bank_transactions
            SET is_reconciled = true,
                matched_journal_entry_id = @JournalEntryId
            WHERE id = @Id AND tenant_id = @TenantId AND is_reconciled = false
            """,
            new { Id = req.BankTransactionId, req.JournalEntryId, TenantId = tenantId });

        if (rows == 0)
            return NotFound("Bank transaction not found or already reconciled.");

        return Ok();
    }
}
