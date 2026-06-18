using Coeurva.Api.DTOs.Onboarding;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/onboarding")]
[Authorize]
public class OnboardingController(
    DapperContext dapperContext,
    ILogger<OnboardingController> logger) : ControllerBase
{
    // PATCH /api/onboarding/tenant
    // Updates name, business_type, currency, and timezone for the caller's tenant.
    // Resolved by owner_id from the JWT — no X-Tenant-Slug header required.
    [HttpPatch("tenant")]
    public async Task<IActionResult> UpdateTenant([FromBody] UpdateTenantRequest request)
    {
        if (!TryGetOwnerId(out var ownerId)) return Unauthorized();

        using var conn = dapperContext.CreateConnection();

        var rows = await conn.ExecuteAsync("""
            UPDATE tenants
               SET name                 = @Name,
                   business_type        = @BusinessType,
                   default_currency     = @Currency,
                   timezone             = @Timezone,
                   onboarding_completed  = TRUE,
                   updated_at           = @Now
             WHERE owner_id = @OwnerId
            """,
            new
            {
                Name         = request.BusinessName,
                BusinessType = request.BusinessType,
                Currency     = request.Currency,
                Timezone     = request.Timezone,
                Now          = DateTime.UtcNow,
                OwnerId      = ownerId,
            });

        if (rows == 0) return NotFound(new { error = "Tenant not found for this user." });

        logger.LogInformation("Tenant updated during onboarding for owner {OwnerId}", ownerId);
        return NoContent();
    }

    // POST /api/onboarding/invites
    // Stores pending team invites for the caller's tenant.
    [HttpPost("invites")]
    public async Task<IActionResult> CreateInvites([FromBody] CreateInvitesRequest request)
    {
        if (!TryGetOwnerId(out var ownerId)) return Unauthorized();
        if (request.Invites is not { Count: > 0 }) return NoContent();

        using var conn = dapperContext.CreateConnection();

        var tenantId = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT id FROM tenants WHERE owner_id = @OwnerId LIMIT 1",
            new { OwnerId = ownerId });

        if (tenantId is null) return NotFound(new { error = "Tenant not found for this user." });

        var now = DateTime.UtcNow;
        var rows = request.Invites.Select(i => new
        {
            Id       = Guid.NewGuid(),
            TenantId = tenantId.Value,
            Email    = i.Email.ToLowerInvariant().Trim(),
            Role     = i.Role,
            Token    = Guid.NewGuid(),
            Status   = "pending",
            Created  = now,
            Updated  = now,
        });

        await conn.ExecuteAsync("""
            INSERT INTO tenant_invites (id, tenant_id, email, role, token, status, created_at, updated_at)
            VALUES (@Id, @TenantId, @Email, @Role, @Token, @Status, @Created, @Updated)
            ON CONFLICT DO NOTHING
            """, rows);

        logger.LogInformation(
            "{Count} invite(s) stored for tenant {TenantId}", request.Invites.Count, tenantId);

        return NoContent();
    }

    private bool TryGetOwnerId(out Guid id)
    {
        var raw = User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out id);
    }
}
