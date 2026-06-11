using Coeurva.Api.Authorization;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/audit-log")]
[Authorize(Policy = Policies.FinanceAccess)]
public class AuditController(IAuditService auditService) : ControllerBase
{
    private const int MaxLimit = 200;

    [HttpGet]
    public async Task<IActionResult> GetAuditLog(
        [FromQuery] Guid? userId = null,
        [FromQuery] string? entityType = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (page < 1)
            return BadRequest(new { error = "page must be >= 1." });

        limit = Math.Clamp(limit, 1, MaxLimit);

        if (dateFrom.HasValue && dateTo.HasValue && dateFrom > dateTo)
            return BadRequest(new { error = "'dateFrom' must be before 'dateTo'." });

        var (items, total) = await auditService.GetAsync(
            page, limit, userId, entityType, dateFrom, dateTo, cancellationToken);

        return Ok(new
        {
            items = items.Select(MapToResponse),
            total,
            page,
            limit
        });
    }

    [HttpDelete]
    public IActionResult DeleteNotAllowed() => StatusCode(405);

    private static object MapToResponse(AuditLog log) => new
    {
        log.Id,
        log.TenantId,
        log.SubAccountId,
        log.UserId,
        log.Action,
        log.EntityType,
        log.EntityId,
        log.BeforeSnapshot,
        log.AfterSnapshot,
        log.IpAddress,
        log.CreatedAt
    };
}
