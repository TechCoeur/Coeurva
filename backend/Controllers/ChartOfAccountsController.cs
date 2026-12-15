using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("chart-of-accounts")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class ChartOfAccountsController(
    IChartOfAccountRepository coaRepository,
    ITenantContext tenantContext,
    IAuditService auditService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? type     = null,
        [FromQuery] bool?   isActive = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var accounts = await coaRepository.GetListAsync(
            tenantId, type, isActive, tenantContext.ActiveSubAccountId, cancellationToken);

        return Ok(accounts);
    }

    [HttpPost]
    [Authorize(Policy = Policies.FinanceAccess)]
    public async Task<IActionResult> Create(
        [FromBody] CreateCoaRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(request.Code))
            return UnprocessableEntity(new { error = "Account code is required." });

        if (string.IsNullOrWhiteSpace(request.Name))
            return UnprocessableEntity(new { error = "Account name is required." });

        var validTypes = new[] { "asset", "liability", "equity", "revenue", "expense" };
        if (!validTypes.Contains(request.AccountType))
            return UnprocessableEntity(new { error = "Invalid account type." });

        var validTax = new[] { "vat_output", "vat_input", "ewt", "exempt", "none" };
        var taxTreatment = request.TaxTreatment ?? "none";
        if (!validTax.Contains(taxTreatment))
            return UnprocessableEntity(new { error = "Invalid tax treatment." });

        var account = new ChartOfAccount
        {
            Id           = Guid.NewGuid(),
            TenantId     = tenantId,
            AccountCode  = request.Code.Trim(),
            AccountName  = request.Name.Trim(),
            AccountType  = request.AccountType,
            ParentId     = request.ParentId,
            TaxTreatment = taxTreatment,
            IsSystem     = false,
            IsActive     = true,
            CreatedAt    = DateTime.UtcNow,
        };

        await coaRepository.InsertAsync(account, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "coa.created",
            EntityType:    "ChartOfAccount",
            EntityId:      account.Id,
            AfterSnapshot: new { account.AccountCode, account.AccountName, account.AccountType }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, new
        {
            account.Id,
            Code         = account.AccountCode,
            Name         = account.AccountName,
            AccountType  = account.AccountType,
            account.ParentId,
            account.IsSystem,
            account.IsActive,
            account.TaxTreatment,
        });
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = Policies.FinanceAccess)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateCoaRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var validTax = new[] { "vat_output", "vat_input", "ewt", "exempt", "none" };
        if (request.TaxTreatment is not null && !validTax.Contains(request.TaxTreatment))
            return UnprocessableEntity(new { error = "Invalid tax treatment." });

        // CRVA-96: "" or "auto" clears the override (falls back to the derived default).
        var clearCategory = request.CashFlowCategory is "" or "auto";
        if (request.CashFlowCategory is not null && !clearCategory && !CashFlowCategories.All.Contains(request.CashFlowCategory))
            return UnprocessableEntity(new { error = "Invalid cash-flow category." });

        var updated = await coaRepository.UpdateAsync(
            id, tenantId,
            request.Code?.Trim(),
            request.Name?.Trim(),
            request.IsActive,
            request.TaxTreatment,
            cancellationToken,
            clearCategory ? null : request.CashFlowCategory,
            clearCategory);

        if (updated is null)
            return NotFound();

        await auditService.LogAsync(new AuditEntry(
            Action:        "coa.updated",
            EntityType:    "ChartOfAccount",
            EntityId:      id,
            AfterSnapshot: request
        ), cancellationToken);

        return Ok(new
        {
            updated.Id,
            Code         = updated.AccountCode,
            Name         = updated.AccountName,
            AccountType  = updated.AccountType,
            updated.ParentId,
            updated.IsSystem,
            updated.IsActive,
            updated.TaxTreatment,
            updated.CashFlowCategory,
        });
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.FinanceAccess)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var account = await coaRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (account is null)
            return NotFound();

        if (account.IsSystem)
            return Conflict(new { error = "System accounts cannot be deleted." });

        if (await coaRepository.HasJournalLinesAsync(id, cancellationToken))
            return Conflict(new { error = "This account has journal entry lines and cannot be deleted. Deactivate it instead." });

        await coaRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "coa.deleted",
            EntityType:    "ChartOfAccount",
            EntityId:      id,
            AfterSnapshot: null
        ), cancellationToken);

        return NoContent();
    }
}

public record CreateCoaRequest(
    string  Code,
    string  Name,
    string  AccountType,
    Guid?   ParentId     = null,
    string? TaxTreatment = null);

public record UpdateCoaRequest(
    string? Code         = null,
    string? Name         = null,
    bool?   IsActive     = null,
    string? TaxTreatment = null,
    string? CashFlowCategory = null);
