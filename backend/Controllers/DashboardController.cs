using Coeurva.Api.Authorization;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class DashboardController(
    IDashboardRepository dashboardRepository,
    ITenantContext tenantContext) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var summary = await dashboardRepository.GetSummaryAsync(tenantId, cancellationToken);
        return Ok(summary);
    }

    [HttpGet("revenue-trend")]
    public async Task<IActionResult> GetRevenueTrend(
        [FromQuery] int months = 12,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        if (months is < 1 or > 36) months = 12;

        var trend = await dashboardRepository.GetRevenueTrendAsync(tenantId, months, cancellationToken);
        return Ok(trend);
    }
}
