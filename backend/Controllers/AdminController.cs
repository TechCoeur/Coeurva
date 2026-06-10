using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("admin")]
[AdminApiKey]
public class AdminController(IChainHashService chainHashService) : ControllerBase
{
    /// <summary>
    /// GET /admin/tenants/{tenantId}/verify-chain?entity=Invoice|JournalEntry
    /// Walks the full chain for a tenant and returns per-record verification status.
    /// Requires X-Admin-Api-Key header matching ADMIN_API_KEY env var.
    /// </summary>
    [HttpGet("tenants/{tenantId:guid}/verify-chain")]
    public async Task<IActionResult> VerifyChain(
        Guid tenantId,
        [FromQuery] string entity = "Invoice",
        CancellationToken cancellationToken = default)
    {
        ChainVerificationResult result;
        try
        {
            result = await chainHashService.VerifyChainAsync(tenantId, entity, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        return Ok(new
        {
            tenantId,
            entity,
            result.IsValid,
            result.TotalRecords,
            result.FirstBrokenAt,
            result.BrokenReason,
            records = result.Records.Select(r => new
            {
                r.SequencePosition,
                r.Id,
                status = r.Status.ToString().ToLowerInvariant()   // "valid" | "broken" | "unknown"
            })
        });
    }
}
