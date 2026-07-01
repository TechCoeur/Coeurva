using Coeurva.Api.Authorization;
using Coeurva.Api.DTOs.Settings;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/settings")]
[Authorize]
public class SettingsController(
    IValidator<UpdateProfileRequest> profileValidator,
    IValidator<UpdateInvoicePrefixRequest> invoicePrefixValidator,
    ITenantContext tenantContext,
    IStorageService storageService,
    ISettingsRepository settingsRepository) : ControllerBase
{
    public const long MaxLogoBytes = 2 * 1024 * 1024; // 2 MB
    public const string LogoOversizeError = "Logo must be under 2MB.";
    public const string LogoTypeError = "Logo must be a JPEG or PNG image.";

    private static readonly HashSet<string> AllowedLogoTypes =
        ["image/jpeg", "image/png"];

    // GET /api/settings/profile
    [HttpGet("profile")]
    [Authorize(Policy = Policies.ViewerOrAbove)]
    public async Task<IActionResult> GetProfile()
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var profile = await settingsRepository.GetProfileAsync(tenant.Id);
        return profile is null ? NotFound() : Ok(profile);
    }

    // PATCH /api/settings/profile
    [HttpPatch("profile")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
    {
        var validation = await profileValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
            return UnprocessableEntity(new { errors });
        }

        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        await settingsRepository.UpdateProfileAsync(tenant.Id, request);
        return NoContent();
    }

    // POST /api/settings/logo
    [HttpPost("logo")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> UploadLogo(IFormFile file, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        if (file is null || file.Length == 0)
            return BadRequest(new { error = "No file provided." });

        if (file.Length > MaxLogoBytes)
            return BadRequest(new { error = LogoOversizeError });

        if (!AllowedLogoTypes.Contains(file.ContentType))
            return BadRequest(new { error = LogoTypeError });

        var ext = file.ContentType == "image/png" ? "png" : "jpg";
        var path = $"{tenant.Id}/logo.{ext}";

        try
        {
            await using var stream = file.OpenReadStream();
            var upload = await storageService.UploadAsync(
                StorageBucket.Logos, path, stream, file.ContentType, cancellationToken);

            var logoUrl = upload.PublicUrl ?? storageService.GetPublicUrl(StorageBucket.Logos, path);

            await settingsRepository.UpdateLogoUrlAsync(tenant.Id, logoUrl);

            return Ok(new { logoUrl });
        }
        catch (StorageException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
    }

    // GET /api/settings/invoice-prefix
    [HttpGet("invoice-prefix")]
    [Authorize(Policy = Policies.ViewerOrAbove)]
    public async Task<IActionResult> GetInvoicePrefix()
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        var prefix = await settingsRepository.GetInvoicePrefixAsync(tenant.Id);
        return Ok(new InvoicePrefixResponse(prefix));
    }

    // PATCH /api/settings/invoice-prefix
    [HttpPatch("invoice-prefix")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> UpdateInvoicePrefix([FromBody] UpdateInvoicePrefixRequest request)
    {
        var validation = await invoicePrefixValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
            return UnprocessableEntity(new { errors });
        }

        var tenant = tenantContext.Tenant;
        if (tenant is null) return NotFound();

        await settingsRepository.UpdateInvoicePrefixAsync(tenant.Id, request.Prefix);
        return NoContent();
    }
}
