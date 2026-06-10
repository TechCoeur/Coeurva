using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("invoices")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class InvoicesController(
    IInvoiceRepository invoiceRepository,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoices = await invoiceRepository.GetAllAsync(tenantId, includeDeleted, cancellationToken);
        return Ok(invoices);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Create(
        [FromBody] CreateInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = new Invoice
        {
            TenantId = tenantId,
            InvoiceNumber = request.InvoiceNumber,
            Amount = request.Amount,
            IssuedDate = request.IssuedDate
        };

        var created = await invoiceRepository.InsertAsync(invoice, cancellationToken);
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

        await invoiceRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        return NoContent();
    }
}

public record CreateInvoiceRequest(string InvoiceNumber, decimal Amount, DateTimeOffset IssuedDate);
