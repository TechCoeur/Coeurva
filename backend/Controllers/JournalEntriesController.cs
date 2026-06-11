using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("journal-entries")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class JournalEntriesController(
    IJournalEntryRepository journalEntryRepository,
    IAuditService auditService,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var entries = await journalEntryRepository.GetAllAsync(tenantId, includeDeleted, cancellationToken);
        return Ok(entries);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Create(
        [FromBody] CreateJournalEntryRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var entry = new JournalEntry
        {
            TenantId    = tenantId,
            EntryNumber = request.EntryNumber,
            Amount      = request.Amount,
            EntryDate   = request.EntryDate
        };

        var created = await journalEntryRepository.InsertAsync(entry, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "journal_entry.posted",
            EntityType:    "JournalEntry",
            EntityId:      created.Id,
            AfterSnapshot: new { created.EntryNumber, created.Amount, created.EntryDate }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, created);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> SoftDelete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        await journalEntryRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        return NoContent();
    }
}

public record CreateJournalEntryRequest(string EntryNumber, decimal Amount, DateTimeOffset EntryDate);
