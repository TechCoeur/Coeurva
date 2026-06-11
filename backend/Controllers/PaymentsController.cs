using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("payments")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class PaymentsController(
    IPaymentRepository paymentRepository,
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

        var payments = await paymentRepository.GetAllAsync(tenantId, includeDeleted, cancellationToken);
        return Ok(payments);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Record(
        [FromBody] RecordPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var payment = new Payment
        {
            TenantId        = tenantId,
            ReferenceNumber = request.ReferenceNumber,
            Amount          = request.Amount,
            PaidAt          = request.PaidAt
        };

        var recorded = await paymentRepository.InsertAsync(payment, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "payment.recorded",
            EntityType:    "Payment",
            EntityId:      recorded.Id,
            AfterSnapshot: new { recorded.ReferenceNumber, recorded.Amount, recorded.PaidAt }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetAll), new { }, recorded);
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

        await paymentRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        return NoContent();
    }
}

public record RecordPaymentRequest(string ReferenceNumber, decimal Amount, DateTimeOffset PaidAt);
