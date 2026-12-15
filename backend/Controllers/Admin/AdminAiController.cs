using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

/// <summary>CRVA-98 (105c): TechCoeur kill switch per tenant + usage/cost overview. Takes effect immediately (checked on every request).</summary>
[ApiController]
[Route("api/admin/ai")]
[Authorize(Policy = Policies.AdminOnly)]
[AdminActivity]
public class AdminAiController(IAiStateStore store, IAuditService auditService) : ControllerBase
{
    [HttpGet("usage")]
    public async Task<IActionResult> Usage([FromQuery] int days = 30) =>
        Ok(await store.GetUsageSummaryAsync(Math.Clamp(days, 1, 365)));

    [HttpPut("tenants/{tenantId:guid}")]
    public async Task<IActionResult> SetKillSwitch(Guid tenantId, [FromBody] KillSwitchRequest request)
    {
        await store.SetAdminDisabledAsync(tenantId, request.Disabled, request.Reason);
        await auditService.LogAsync(new AuditEntry(request.Disabled ? "ai.admin_disabled" : "ai.admin_enabled", "AiSettings", tenantId));
        return NoContent();
    }
}

public record KillSwitchRequest(bool Disabled, string? Reason);
