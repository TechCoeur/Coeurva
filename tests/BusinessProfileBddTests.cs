using System.Security.Claims;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Reminders;
using Coeurva.Api.DTOs.Settings;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Tests;

/// <summary>
/// BDD scenarios for the Business Profile Management feature.
///
///   Feature: Business Profile Management
///
///   Scenario 1 — Owner updates business profile fields
///     Given I am logged in as a tenant Owner
///     When I PATCH /api/settings/profile with valid fields
///     Then the profile is saved (HTTP 204)
///     And the repository receives the correct values
///
///   Scenario 2 — Owner uploads a business logo
///     Given I am on the Business Profile settings page
///     When I POST a PNG or JPEG image under 2 MB to /api/settings/logo
///     Then the file is forwarded to StorageService with bucket = Logos
///     And the logo URL is persisted via ISettingsRepository
///     And the response contains { logoUrl }
///
///   Scenario 3 — Logo upload rejected for oversized file
///     Given I am on the Business Profile page
///     When I upload an image larger than 2 MB
///     Then HTTP 400 is returned with "Logo must be under 2MB."
///     And ISettingsRepository.UpdateLogoUrlAsync is never called
/// </summary>
public class BusinessProfileBddTests
{
    // ── Shared infrastructure ─────────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid FixedOwnerId  = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private sealed class StubTenantContext : ITenantContext
    {
        public Tenant? Tenant { get; } = new()
        {
            Id   = FixedTenantId,
            Name = "TechCoeur HQ",
            Slug = "techcoeur",
        };
        public Guid? TenantId   => Tenant?.Id;
        public bool  HasTenant  => true;
        public void  SetTenant(Tenant tenant) { }
        public Guid? ActiveSubAccountId => null;
        public void  SetSubAccountId(Guid? subAccountId) { }
    }

    private sealed class CapturingSettingsRepository : ISettingsRepository
    {
        public record UpdateCall(Guid TenantId, UpdateProfileRequest Request);
        public record LogoCall(Guid TenantId, string LogoUrl);

        public List<UpdateCall> UpdateCalls { get; } = [];
        public List<LogoCall>   LogoCalls   { get; } = [];

        public ProfileResponse? ProfileToReturn { get; set; }

        public Task<ProfileResponse?> GetProfileAsync(Guid tenantId) =>
            Task.FromResult(ProfileToReturn);

        public Task UpdateProfileAsync(Guid tenantId, UpdateProfileRequest request)
        {
            UpdateCalls.Add(new UpdateCall(tenantId, request));
            return Task.CompletedTask;
        }

        public Task UpdateLogoUrlAsync(Guid tenantId, string logoUrl)
        {
            LogoCalls.Add(new LogoCall(tenantId, logoUrl));
            return Task.CompletedTask;
        }

        public string InvoicePrefixToReturn { get; set; } = "INV";
        public List<(Guid TenantId, string Prefix)> InvoicePrefixCalls { get; } = [];

        public Task<string> GetInvoicePrefixAsync(Guid tenantId) =>
            Task.FromResult(InvoicePrefixToReturn);

        public Task UpdateInvoicePrefixAsync(Guid tenantId, string prefix)
        {
            InvoicePrefixCalls.Add((tenantId, prefix));
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingStorageService : IStorageService
    {
        public record UploadCall(StorageBucket Bucket, string Path, string ContentType);

        public List<UploadCall> UploadCalls { get; } = [];
        public string PublicUrlToReturn { get; set; } = "https://supabase.example/storage/v1/object/public/logos/test/logo.png";

        public Task<DTOs.Storage.UploadResponse> UploadAsync(
            StorageBucket bucket, string path, Stream content,
            string contentType, CancellationToken cancellationToken = default)
        {
            UploadCalls.Add(new UploadCall(bucket, path, contentType));
            var response = new DTOs.Storage.UploadResponse(
                "logos", path, System.IO.Path.GetFileName(path),
                content.Length, contentType, PublicUrlToReturn);
            return Task.FromResult(response);
        }

        public Task<DTOs.Storage.SignedUrlResponse> GetSignedUrlAsync(
            StorageBucket bucket, string path, int expiresInSeconds = 3600) =>
            Task.FromResult(new DTOs.Storage.SignedUrlResponse(PublicUrlToReturn, DateTime.UtcNow.AddHours(1)));

        public string GetPublicUrl(StorageBucket bucket, string path) => PublicUrlToReturn;

        public Task DeleteAsync(StorageBucket bucket, string path) => Task.CompletedTask;
    }

    private sealed class NoopReminderRuleRepository : IReminderRuleRepository
    {
        public Task<ReminderRule> InsertAsync(ReminderRule rule, CancellationToken ct = default)
            => Task.FromResult(rule);

        public Task<ReminderRule?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<ReminderRule?>(null);

        public Task<IEnumerable<ReminderRule>> GetAllAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<ReminderRule>());

        public Task<bool> UpdateAsync(Guid id, Guid tenantId, int? daysOffset, bool? isEnabled, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> RemoveAsync(Guid id, Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<IEnumerable<ReminderRule>> GetAllEnabledAsync(CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<ReminderRule>());

        public Task<bool> HasBeenSentAsync(Guid invoiceId, Guid ruleId, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task LogSentAsync(Guid invoiceId, Guid ruleId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private static SettingsController BuildController(
        ISettingsRepository? repo = null,
        IStorageService? storage = null,
        IValidator<UpdateProfileRequest>? validator = null)
    {
        var controller = new SettingsController(
            validator ?? new UpdateProfileRequestValidator(),
            new UpdateInvoicePrefixRequestValidator(),
            new CreateReminderRuleRequestValidator(),
            new UpdateReminderRuleRequestValidator(),
            new StubTenantContext(),
            storage  ?? new CapturingStorageService(),
            repo     ?? new CapturingSettingsRepository(),
            new NoopReminderRuleRepository());

        var claims = new[] { new Claim("sub", FixedOwnerId.ToString()) };
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            }
        };
        return controller;
    }

    private static IFormFile MakeFormFile(
        long sizeBytes, string contentType = "image/png", string fileName = "logo.png")
    {
        var bytes  = new byte[sizeBytes];
        var stream = new MemoryStream(bytes);
        var file   = new FormFile(stream, 0, sizeBytes, "file", fileName)
        {
            Headers     = new HeaderDictionary(),
            ContentType = contentType,
        };
        return file;
    }

    // ── Scenario 1: Owner updates profile fields ──────────────────────────────

    [Fact]
    public async Task Scenario1_PatchProfile_ValidRequest_Returns204()
    {
        // Given: a valid UpdateProfileRequest from a tenant Owner
        var repo    = new CapturingSettingsRepository();
        var ctrl    = BuildController(repo: repo);
        var request = new UpdateProfileRequest(
            BusinessName:    "TechCoeur HQ",
            Tin:             "123-456-789-000",
            Address:         "5F Ayala Tower One, Makati City",
            Phone:           "+63 2 8888 0000",
            Email:           "boon.quitoriano@gmail.com",
            DefaultCurrency: "PHP");

        // When: PATCH /api/settings/profile is called
        var result = await ctrl.UpdateProfile(request);

        // Then: HTTP 204 No Content is returned — save was successful
        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Scenario1_PatchProfile_ForwardsCorrectValues_ToRepository()
    {
        // Given: a valid request
        var repo    = new CapturingSettingsRepository();
        var ctrl    = BuildController(repo: repo);
        var request = new UpdateProfileRequest(
            BusinessName:    "Updated Corp",
            Tin:             "987-000-111",
            Address:         "Unit 1, Bonifacio Global City",
            Phone:           "+63917 555 0001",
            Email:           "hello@updatedcorp.ph",
            DefaultCurrency: "USD");

        // When: the controller processes the PATCH
        await ctrl.UpdateProfile(request);

        // Then: the repository received exactly one call with the correct tenant and values
        Assert.Single(repo.UpdateCalls);
        var call = repo.UpdateCalls[0];
        Assert.Equal(FixedTenantId,       call.TenantId);
        Assert.Equal("Updated Corp",      call.Request.BusinessName);
        Assert.Equal("987-000-111",       call.Request.Tin);
        Assert.Equal("USD",               call.Request.DefaultCurrency);
        Assert.Equal("hello@updatedcorp.ph", call.Request.Email);
    }

    [Fact]
    public async Task Scenario1_PatchProfile_EmptyBusinessName_Returns422()
    {
        // Given: a request with an empty BusinessName
        var ctrl    = BuildController();
        var request = new UpdateProfileRequest(
            BusinessName:    "",
            Tin:             null,
            Address:         null,
            Phone:           null,
            Email:           null,
            DefaultCurrency: "PHP");

        // When: the controller processes the PATCH
        var result = await ctrl.UpdateProfile(request);

        // Then: HTTP 422 Unprocessable Entity is returned
        Assert.IsType<UnprocessableEntityObjectResult>(result);
    }

    [Fact]
    public async Task Scenario1_PatchProfile_InvalidCurrency_Returns422WithFieldError()
    {
        // Given: a request with an unrecognised currency code
        var ctrl    = BuildController();
        var request = new UpdateProfileRequest(
            BusinessName:    "My Corp",
            Tin:             null,
            Address:         null,
            Phone:           null,
            Email:           null,
            DefaultCurrency: "XYZ");

        // When: the controller processes the PATCH
        var result = await ctrl.UpdateProfile(request);

        // Then: 422 is returned and the error payload mentions the DefaultCurrency field
        var unprocessable = Assert.IsType<UnprocessableEntityObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(unprocessable.Value);
        Assert.Contains("defaultCurrency", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scenario1_PatchProfile_InvalidEmail_Returns422()
    {
        // Given: a request with a malformed email
        var ctrl    = BuildController();
        var request = new UpdateProfileRequest(
            BusinessName:    "My Corp",
            Tin:             null,
            Address:         null,
            Phone:           null,
            Email:           "not-an-email",
            DefaultCurrency: "PHP");

        // When: the PATCH is processed
        var result = await ctrl.UpdateProfile(request);

        // Then: validation rejects the malformed email address
        Assert.IsType<UnprocessableEntityObjectResult>(result);
    }

    [Fact]
    public async Task Scenario1_PatchProfile_EmptyEmail_IsAllowed()
    {
        // Given: a request with no email (optional field)
        var repo    = new CapturingSettingsRepository();
        var ctrl    = BuildController(repo: repo);
        var request = new UpdateProfileRequest(
            BusinessName:    "My Corp",
            Tin:             null,
            Address:         null,
            Phone:           null,
            Email:           "",
            DefaultCurrency: "PHP");

        // When: the PATCH is processed
        var result = await ctrl.UpdateProfile(request);

        // Then: the optional email field is accepted and the save proceeds
        Assert.IsType<NoContentResult>(result);
    }

    // ── Scenario 2: Owner uploads a business logo ─────────────────────────────

    [Fact]
    public async Task Scenario2_UploadLogo_ValidPng_Returns200WithLogoUrl()
    {
        // Given: a valid 512 KB PNG file
        var storage = new CapturingStorageService();
        var repo    = new CapturingSettingsRepository();
        var ctrl    = BuildController(repo: repo, storage: storage);
        var file    = MakeFormFile(512 * 1024, "image/png", "logo.png");

        // When: POST /api/settings/logo is called
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: HTTP 200 is returned
        var ok = Assert.IsType<OkObjectResult>(result);

        // And: the response body contains the logoUrl
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("logoUrl", json);
    }

    [Fact]
    public async Task Scenario2_UploadLogo_ValidJpeg_IsAccepted()
    {
        // Given: a 1 MB JPEG file
        var storage = new CapturingStorageService();
        var ctrl    = BuildController(storage: storage);
        var file    = MakeFormFile(1024 * 1024, "image/jpeg", "logo.jpg");

        // When: the upload is processed
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: JPEG files are accepted and HTTP 200 is returned
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task Scenario2_UploadLogo_UsesLogosBucket()
    {
        // Given: a valid PNG logo
        var storage = new CapturingStorageService();
        var ctrl    = BuildController(storage: storage);
        var file    = MakeFormFile(512 * 1024, "image/png");

        // When: the upload is processed
        await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: StorageService.UploadAsync was called with bucket = Logos
        Assert.Single(storage.UploadCalls);
        Assert.Equal(StorageBucket.Logos, storage.UploadCalls[0].Bucket);
    }

    [Fact]
    public async Task Scenario2_UploadLogo_PathContainsTenantId()
    {
        // Given: a valid PNG logo
        var storage = new CapturingStorageService();
        var ctrl    = BuildController(storage: storage);
        var file    = MakeFormFile(512 * 1024, "image/png");

        // When: the upload is processed
        await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: the storage path is scoped to the current tenant
        var uploadPath = storage.UploadCalls[0].Path;
        Assert.StartsWith(FixedTenantId.ToString(), uploadPath);
    }

    [Fact]
    public async Task Scenario2_UploadLogo_PersistsLogoUrl_ViaRepository()
    {
        // Given: a valid PNG logo and a known public URL from StorageService
        var storage = new CapturingStorageService
        {
            PublicUrlToReturn = $"https://cdn.example/logos/{FixedTenantId}/logo.png"
        };
        var repo = new CapturingSettingsRepository();
        var ctrl = BuildController(repo: repo, storage: storage);
        var file = MakeFormFile(512 * 1024, "image/png");

        // When: the upload succeeds
        await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: the logo URL is written to the tenant record
        Assert.Single(repo.LogoCalls);
        Assert.Equal(FixedTenantId, repo.LogoCalls[0].TenantId);
        Assert.Equal(storage.PublicUrlToReturn, repo.LogoCalls[0].LogoUrl);
    }

    // ── Scenario 3: Logo upload rejected for oversized file ───────────────────

    [Fact]
    public async Task Scenario3_OversizedFile_Returns400()
    {
        // Given: a file that exceeds the 2 MB limit
        var ctrl = BuildController();
        var file = MakeFormFile(SettingsController.MaxLogoBytes + 1, "image/png");

        // When: POST /api/settings/logo is called
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: HTTP 400 Bad Request is returned
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Scenario3_OversizedFile_ErrorMessage_IsCorrect()
    {
        // Given: a file that is exactly 1 byte over the 2 MB limit
        var ctrl = BuildController();
        var file = MakeFormFile(SettingsController.MaxLogoBytes + 1, "image/png");

        // When: the controller processes the upload
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: the error message matches the spec exactly
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(bad.Value);
        Assert.Contains(SettingsController.LogoOversizeError, json);
    }

    [Fact]
    public async Task Scenario3_OversizedFile_RepositoryIsNeverCalled()
    {
        // Given: an oversized file
        var repo = new CapturingSettingsRepository();
        var ctrl = BuildController(repo: repo);
        var file = MakeFormFile(SettingsController.MaxLogoBytes + 1, "image/png");

        // When: the upload is attempted
        await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: the previous logo is unchanged — UpdateLogoUrlAsync was never invoked
        Assert.Empty(repo.LogoCalls);
    }

    [Fact]
    public async Task Scenario3_ExactlyAtLimit_IsAccepted()
    {
        // Given: a file that is exactly 2 MB (boundary condition — must be accepted)
        var storage = new CapturingStorageService();
        var ctrl    = BuildController(storage: storage);
        var file    = MakeFormFile(SettingsController.MaxLogoBytes, "image/png");

        // When: the upload is processed
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: a file at exactly the limit is accepted
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task Scenario3_UnsupportedContentType_Returns400WithTypeError()
    {
        // Given: a GIF image (not allowed — only JPEG and PNG are permitted)
        var ctrl = BuildController();
        var file = MakeFormFile(100 * 1024, "image/gif", "logo.gif");

        // When: the upload is attempted
        var result = await ctrl.UploadLogo(file, CancellationToken.None);

        // Then: HTTP 400 is returned with the type error message
        var bad  = Assert.IsType<BadRequestObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(bad.Value);
        Assert.Contains(SettingsController.LogoTypeError, json);
    }
}
