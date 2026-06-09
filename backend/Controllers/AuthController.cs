using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(
    IAuthService authService,
    IValidator<RegisterRequest> registerValidator,
    DapperContext dapperContext,
    ILogger<AuthController> logger) : ControllerBase
{
    // POST /api/auth/register
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        // FluentValidation — return 422 with field-level errors on failure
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
    [HttpGet("me")]
    [Authorize]
    public IActionResult Me()
    {
        var userId = User.FindFirst("sub")?.Value;
        var email  = User.FindFirst("email")?.Value;
        return Ok(new { userId, email });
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

        using var conn = dapperContext.CreateConnection();

        var existingTenantId = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT id FROM tenants WHERE owner_id = @OwnerId LIMIT 1",
            new { OwnerId = userId });

        if (existingTenantId.HasValue)
            return Ok(new EnsureTenantResponse(IsNew: false, TenantId: existingTenantId.Value));

        var tenantId = Guid.NewGuid();
        var slug     = GenerateSlug(name, tenantId);
        var now      = DateTime.UtcNow;

        await conn.ExecuteAsync("""
            INSERT INTO tenants (id, name, slug, owner_id, default_currency, is_active, created_at, updated_at)
            VALUES (@Id, @Name, @Slug, @OwnerId, @DefaultCurrency, TRUE, @CreatedAt, @UpdatedAt)
            """,
            new
            {
                Id              = tenantId,
                Name            = name,
                Slug            = slug,
                OwnerId         = userId,
                DefaultCurrency = "PHP",
                CreatedAt       = now,
                UpdatedAt       = now,
            });

        logger.LogInformation(
            "Tenant {TenantId} created via OAuth for owner {OwnerId} ({Email})",
            tenantId, userId, email);

        return Ok(new EnsureTenantResponse(IsNew: true, TenantId: tenantId));
    }

    private static string GenerateSlug(string name, Guid tenantId)
    {
        var base64 = Convert.ToBase64String(tenantId.ToByteArray())
            .Replace("/", "").Replace("+", "").Replace("=", "");

        var slug = name.ToLowerInvariant();
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\s-]", "");
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"\s+", "-");
        slug = slug.Trim('-');
        if (slug.Length > 60) slug = slug[..60].TrimEnd('-');

        return $"{slug}-{base64[..6]}";
    }
}
