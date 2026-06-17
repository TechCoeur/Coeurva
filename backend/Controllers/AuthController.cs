using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(
    IAuthService authService,
    IValidator<RegisterRequest> registerValidator,
    IOAuthTenantService oauthTenantService,
    AppDbContext db) : ControllerBase
{
    // POST /api/auth/register
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var validation = await registerValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            var fieldErrors = validation.Errors
                .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(e => e.ErrorMessage).ToArray());

            return UnprocessableEntity(new { errors = fieldErrors });
        }

        try
        {
            var result = await authService.RegisterAsync(request);
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (AuthException ex) when (ex.StatusCode == 409)
        {
            return Conflict(new
            {
                errors = new Dictionary<string, string[]>
                {
                    ["email"] = ["An account with this email already exists."]
                }
            });
        }
        catch (AuthException ex)
        {
            return StatusCode(ex.StatusCode, new { error = ex.Message });
        }
    }

    // POST /api/auth/login
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        try
        {
            var result = await authService.LoginAsync(request);
            return Ok(result);
        }
        catch (AuthException ex)
        {
            return StatusCode(ex.StatusCode, new { error = ex.Message });
        }
    }

    // GET /api/auth/me
    // Accepts optional X-Tenant-Slug header; when present resolves tenantId and role.
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me([FromHeader(Name = "X-Tenant-Slug")] string? tenantSlug)
    {
        var userId = User.FindFirst("sub")?.Value;
        var email  = User.FindFirst("email")?.Value;

        if (tenantSlug is not null
            && Guid.TryParse(userId, out var userGuid))
        {
            var tenant = await db.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Slug == tenantSlug.ToLowerInvariant() && t.IsActive);

            if (tenant is not null)
            {
                var userRole = await db.UserRoles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.UserId == userGuid && r.TenantId == tenant.Id);

                if (userRole is not null)
                {
                    return Ok(new
                    {
                        userId,
                        email,
                        tenantId = tenant.Id,
                        role = userRole.Role.ToString().ToLowerInvariant()
                    });
                }
            }
        }

        return Ok(new { userId, email, tenantId = (Guid?)null, role = (string?)null });
    }

    // POST /api/auth/ensure-tenant
    // Called by the frontend after OAuth callback to guarantee a tenant row exists.
    // Returns { isNew, tenantId } so the frontend can route new users to onboarding.
    [HttpPost("ensure-tenant")]
    [Authorize]
    public async Task<IActionResult> EnsureTenant()
    {
        var userIdStr = User.FindFirst("sub")?.Value;
        var email     = User.FindFirst("email")?.Value;
        var name      = User.FindFirst("name")?.Value
                     ?? User.FindFirst("full_name")?.Value
                     ?? email ?? "My Business";

        if (!Guid.TryParse(userIdStr, out var userId))
            return Unauthorized();

        var (isNew, tenantId, onboardingCompleted, slug) = await oauthTenantService.EnsureTenantAsync(userId, name, email ?? "");
        return Ok(new EnsureTenantResponse(IsNew: isNew, TenantId: tenantId, OnboardingCompleted: onboardingCompleted, Slug: slug));
    }
}
