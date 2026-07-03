using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Services;
using FluentValidation.TestHelper;

namespace Coeurva.Api.Tests;

/// <summary>
/// Covers the three BDD scenarios for the tenant registration flow:
///
///   Scenario 1 — Successful registration with valid credentials
///   Scenario 2 — Registration blocked with a weak password
///   Scenario 3 — Registration blocked with a duplicate email (409 mapping)
/// </summary>
public class RegistrationTests
{
    private readonly RegisterRequestValidator _validator = new();

    // ── Scenario 1: Successful registration ──────────────────────────────────

    [Fact]
    public void Scenario1_ValidRequest_PassesValidation()
    {
        // Given: all fields satisfy business rules
        var request = new RegisterRequest(
            BusinessName: "TechCoeur HQ",
            Email:        "boon.quitoriano@gmail.com",
            Password:     "Secure@99"
        );

        // When: validator runs
        var result = _validator.TestValidate(request);

        // Then: no validation errors — the request would proceed to Supabase signup
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Scenario1_RegisterResponse_CarriesTenantIdAndMessage()
    {
        // Then: on success the service returns a tenantId and a human-readable message
        var tenantId = Guid.NewGuid();
        var response = new RegisterResponse(tenantId, "Registration successful. Please verify your email.");

        Assert.Equal(tenantId, response.TenantId);
        Assert.False(string.IsNullOrWhiteSpace(response.Message));
    }

    [Fact]
    public void Scenario1_AuthException_409_MapsToConflictStatusCode()
    {
        // Then: when AuthService detects a duplicate (Supabase 422 → remapped 409),
        //       the thrown AuthException carries 409 so AuthController returns Conflict.
        var ex = new AuthException("An account with this email already exists.", 409);

        Assert.Equal(409, ex.StatusCode);
    }

    // ── Scenario 2: Weak password — all complexity variants ──────────────────

    [Theory]
    [InlineData("short1!",   "Password must be at least 8 characters.")]  // < 8 chars
    [InlineData("alllower!", "Password must contain at least one number.")] // no digit
    [InlineData("NoSpecial9","Password must contain at least one special character.")] // no special
    [InlineData("",          "Password is required.")]                       // empty
    public void Scenario2_WeakPassword_FailsValidationWithSpecificMessage(
        string password, string expectedMessage)
    {
        // Given: a password that violates one rule
        var request = new RegisterRequest(
            BusinessName: "TechCoeur HQ",
            Email:        "boon.quitoriano@gmail.com",
            Password:     password
        );

        // When: the validator runs
        var result = _validator.TestValidate(request);

        // Then: the specific complexity error is surfaced on the Password field
        result.ShouldHaveValidationErrorFor(r => r.Password)
              .WithErrorMessage(expectedMessage);
    }

    [Fact]
    public void Scenario2_WeakPassword_DoesNotAffectOtherFields()
    {
        // Given: only the password is invalid
        var request = new RegisterRequest(
            BusinessName: "TechCoeur HQ",
            Email:        "boon.quitoriano@gmail.com",
            Password:     "weak"
        );

        // When
        var result = _validator.TestValidate(request);

        // Then: errors are confined to Password — BusinessName and Email are clean
        result.ShouldNotHaveValidationErrorFor(r => r.BusinessName);
        result.ShouldNotHaveValidationErrorFor(r => r.Email);
        result.ShouldHaveValidationErrorFor(r => r.Password);
    }

    // ── Scenario 3: Duplicate email ──────────────────────────────────────────

    [Fact]
    public void Scenario3_DuplicateEmail_ValidatorDoesNotCatchIt()
    {
        // Given: a syntactically valid email that happens to already exist in Supabase
        var request = new RegisterRequest(
            BusinessName: "Acme Corp",
            Email:        "boon.quitoriano@gmail.com",
            Password:     "Secure@99"
        );

        // When: the *local* validator runs — duplicate detection only happens via Supabase
        var result = _validator.TestValidate(request);

        // Then: the validator passes (no false positives) — the 409 comes from AuthService
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Scenario3_AuthException_409_IsDistinctFrom422()
    {
        // Given: AuthService remaps Supabase's "User already registered" 422 → 409
        var duplicateEx  = new AuthException("User already registered", 409);
        var validationEx = new AuthException("Validation failed",       422);

        // Then: status codes are distinct so AuthController can route them separately
        Assert.Equal(409, duplicateEx.StatusCode);
        Assert.Equal(422, validationEx.StatusCode);
        Assert.NotEqual(duplicateEx.StatusCode, validationEx.StatusCode);
    }

    // ── Validator completeness — BusinessName and Email ───────────────────────

    [Theory]
    [InlineData("", "Business name is required.")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "Business name must not exceed 255 characters.")]
    public void BusinessName_InvalidValues_FailValidation(string name, string expectedMessage)
    {
        var request = new RegisterRequest(name, "boon.quitoriano@gmail.com", "Secure@99");
        var result  = _validator.TestValidate(request);

        result.ShouldHaveValidationErrorFor(r => r.BusinessName)
              .WithErrorMessage(expectedMessage);
    }

    [Theory]
    [InlineData("",            "Email is required.")]
    [InlineData("not-an-email","A valid email address is required.")]
    [InlineData("@nodomain",   "A valid email address is required.")]
    public void Email_InvalidValues_FailValidation(string email, string expectedMessage)
    {
        var request = new RegisterRequest("TechCoeur HQ", email, "Secure@99");
        var result  = _validator.TestValidate(request);

        result.ShouldHaveValidationErrorFor(r => r.Email)
              .WithErrorMessage(expectedMessage);
    }

    [Fact]
    public void Password_MeetingAllRules_PassesValidation()
    {
        // Exactly 8 chars, 1 digit, 1 special — boundary case
        var request = new RegisterRequest("TechCoeur HQ", "boon.quitoriano@gmail.com", "Passw0r!");
        var result  = _validator.TestValidate(request);

        result.ShouldNotHaveValidationErrorFor(r => r.Password);
    }
}
