using Coeurva.Api.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminController : ControllerBase
{
    // GET /api/admin/ping — health check for admin auth
    [HttpGet("ping")]
    public IActionResult Ping() => Ok(new { ok = true, portal = "TechCoeur Support Portal" });
}
