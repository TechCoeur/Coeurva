using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("storage")]
[Authorize]
public class StorageController(IStorageService storageService, ITenantContext tenantContext) : ControllerBase
{
    private static readonly HashSet<string> AllowedContentTypes =
    [
        "image/jpeg", "image/png", "image/webp", "image/gif",
        "application/pdf",
        "text/csv",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    ];

    private const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10 MB

    [HttpPost("upload/{bucket}")]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Upload(string bucket, IFormFile file, CancellationToken cancellationToken)
    {
        if (!TryParseBucket(bucket, out var storageBucket))
            return BadRequest(new { error = $"Unknown bucket: {bucket}" });

        if (file.Length == 0)
            return BadRequest(new { error = "File is empty." });

        if (file.Length > MaxFileSizeBytes)
            return BadRequest(new { error = "File exceeds 10 MB limit." });

        if (!AllowedContentTypes.Contains(file.ContentType))
            return BadRequest(new { error = $"Content type not allowed: {file.ContentType}" });

        var tenantId = tenantContext.TenantId?.ToString() ?? "public";
        var ext = Path.GetExtension(file.FileName);
        var path = $"{tenantId}/{Guid.NewGuid()}{ext}";

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await storageService.UploadAsync(storageBucket, path, stream, file.ContentType, cancellationToken);
            return Ok(result);
        }
        catch (StorageException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
    }

    [HttpGet("signed-url/{bucket}")]
    [Authorize(Policy = Policies.ViewerOrAbove)]
    public async Task<IActionResult> GetSignedUrl(string bucket, [FromQuery] string path, [FromQuery] int expiresIn = 3600)
    {
        if (!TryParseBucket(bucket, out var storageBucket))
            return BadRequest(new { error = $"Unknown bucket: {bucket}" });

        if (string.IsNullOrWhiteSpace(path))
            return BadRequest(new { error = "path is required." });

        // Enforce tenant isolation — path must start with the current tenant's ID
        var tenantId = tenantContext.TenantId?.ToString();
        if (tenantId is not null && !path.StartsWith(tenantId))
            return Forbid();

        try
        {
            var result = await storageService.GetSignedUrlAsync(storageBucket, path, expiresIn);
            return Ok(result);
        }
        catch (StorageException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
    }

    [HttpDelete("{bucket}")]
    [Authorize(Policy = Policies.StaffOrAbove)]
    public async Task<IActionResult> Delete(string bucket, [FromQuery] string path)
    {
        if (!TryParseBucket(bucket, out var storageBucket))
            return BadRequest(new { error = $"Unknown bucket: {bucket}" });

        if (string.IsNullOrWhiteSpace(path))
            return BadRequest(new { error = "path is required." });

        var tenantId = tenantContext.TenantId?.ToString();
        if (tenantId is not null && !path.StartsWith(tenantId))
            return Forbid();

        try
        {
            await storageService.DeleteAsync(storageBucket, path);
            return NoContent();
        }
        catch (StorageException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
    }

    private static bool TryParseBucket(string name, out StorageBucket bucket)
    {
        bucket = name.ToLowerInvariant() switch
        {
            "avatars"  => StorageBucket.Avatars,
            "logos"    => StorageBucket.Logos,
            "invoices" => StorageBucket.Invoices,
            "receipts" => StorageBucket.Receipts,
            "exports"  => StorageBucket.Exports,
            _ => (StorageBucket)(-1)
        };
        return (int)bucket >= 0;
    }
}
