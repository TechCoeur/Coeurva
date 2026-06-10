using Coeurva.Api.Authorization;
using Coeurva.Api.DTOs.Audit;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("audit")]
[Authorize(Policy = Policies.AccountantOrAbove)]
public class AuditController(IAuditService auditService) : ControllerBase
{
    private const int MaxPageSize = 100;

    /// <summary>
    /// GET /audit?page=1&amp;pageSize=20&amp;entityName=Branch&amp;action=Created&amp;from=2025-01-01&amp;to=2025-12-31
    /// Returns a paginated, filtered list of audit log entries for the current tenant.
    /// Requires Accountant role or above.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? entityName = null,
        [FromQuery] string? entityId = null,
        [FromQuery] string? action = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken cancellationToken = default)
    {
        if (page < 1)
            return BadRequest(new { error = "page must be >= 1." });

        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        AuditAction? parsedAction = null;
        if (!string.IsNullOrWhiteSpace(action))
        {
            if (!Enum.TryParse<AuditAction>(action, ignoreCase: true, out var a))
                return BadRequest(new { error = $"Invalid action '{action}'. Valid values: INSERT, UPDATE, SOFT_DELETE." });
            parsedAction = a;
        }

        if (from.HasValue && to.HasValue && from > to)
            return BadRequest(new { error = "'from' must be before 'to'." });

        var (items, total) = await auditService.GetAsync(
            page, pageSize, entityName, entityId, parsedAction, from, to, cancellationToken);

        var response = new AuditLogPageResponse(
            Items: items.Select(MapToResponse).ToList(),
            Page: page,
            PageSize: pageSize,
            TotalCount: total,
            TotalPages: (int)Math.Ceiling(total / (double)pageSize));

        return Ok(response);
    }

    private static AuditLogResponse MapToResponse(AuditLog log) => new(
        log.Id,
        log.TenantId,
        log.UserId,
        log.Action,
        log.EntityName,
        log.EntityId,
        log.OldValues,
        log.NewValues,
        log.IpAddress,
        log.CreatedAt);
}
