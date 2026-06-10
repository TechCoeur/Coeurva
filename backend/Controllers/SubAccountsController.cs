using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/sub-accounts")]
[Authorize(Policy = Policies.OwnerOnly)]
public class SubAccountsController(AppDbContext db, ITenantContext tenantContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var accounts = await db.SubAccounts
            .Where(s => s.TenantId == tenantId)
            .OrderBy(s => s.Name)
            .Select(s => new SubAccountResponse(s.Id, s.Name, s.Description, s.CreatedAt))
            .ToListAsync(cancellationToken);

        return Ok(accounts);
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateSubAccountRequest request,
        CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { error = "Name is required." });

        var account = new SubAccount
        {
            TenantId = tenantId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim()
        };

        db.SubAccounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { },
            new SubAccountResponse(account.Id, account.Name, account.Description, account.CreatedAt));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var account = await db.SubAccounts
            .FirstOrDefaultAsync(s => s.Id == id && s.TenantId == tenantId, cancellationToken);

        if (account is null)
            return NotFound();

        account.IsDeleted = true;
        account.DeletedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}

public record CreateSubAccountRequest(string Name, string? Description);
public record SubAccountResponse(Guid Id, string Name, string? Description, DateTime CreatedAt);
