using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Coeurva.Api.Tests;

public class AuthServiceTests
{
    private const string TestJwtSecret = "G8l9eIoFRh+RxVyyZyuUI6ZKdhZyIkoofHMdat37MBZ8jj8r9Q5k23hwhQyQvjdy0stCwHQjh6TVlPh3YbeDSw==";
    private const string TestSupabaseUrl = "https://fnyxhsictgsmdleceadg.supabase.co";

    // ── JWT validation tests ──────────────────────────────────────────────

    [Fact]
    public void ValidSupabaseToken_PassesJwtValidation()
    {
        var token = BuildToken(
            secret: TestJwtSecret,
            issuer: $"{TestSupabaseUrl}/auth/v1",
            audience: "authenticated",
            notBefore: DateTime.UtcNow.AddHours(-1),
            expiry: DateTime.UtcNow.AddHours(1),
            claims: [new Claim("email", "boon.quitoriano@gmail.com"), new Claim("role", "authenticated")]
        );

        var principal = ValidateToken(token, TestJwtSecret, $"{TestSupabaseUrl}/auth/v1");

        Assert.NotNull(principal);
        // JwtSecurityTokenHandler maps "email" to the long ClaimTypes.Email URI
        var email = principal.FindFirst(ClaimTypes.Email)?.Value
                 ?? principal.FindFirst("email")?.Value;
        Assert.Equal("boon.quitoriano@gmail.com", email);
    }

    [Fact]
    public void ExpiredToken_FailsJwtValidation()
    {
        var token = BuildToken(
            secret: TestJwtSecret,
            issuer: $"{TestSupabaseUrl}/auth/v1",
            audience: "authenticated",
            notBefore: DateTime.UtcNow.AddHours(-2),
            expiry: DateTime.UtcNow.AddHours(-1)
        );

        Assert.Throws<SecurityTokenExpiredException>(() =>
            ValidateToken(token, TestJwtSecret, $"{TestSupabaseUrl}/auth/v1"));
    }

    [Fact]
    public void TokenWithWrongSecret_FailsJwtValidation()
    {
        var token = BuildToken(
            secret: Convert.ToBase64String(Encoding.UTF8.GetBytes("wrong-secret-thats-long-enough-to-be-valid")),
            issuer: $"{TestSupabaseUrl}/auth/v1",
            audience: "authenticated",
            notBefore: DateTime.UtcNow.AddHours(-1),
            expiry: DateTime.UtcNow.AddHours(1)
        );

        Assert.Throws<SecurityTokenSignatureKeyNotFoundException>(() =>
            ValidateToken(token, TestJwtSecret, $"{TestSupabaseUrl}/auth/v1"));
    }

    [Fact]
    public void TokenWithWrongIssuer_FailsJwtValidation()
    {
        var token = BuildToken(
            secret: TestJwtSecret,
            issuer: "https://evil.example.com/auth/v1",
            audience: "authenticated",
            notBefore: DateTime.UtcNow.AddHours(-1),
            expiry: DateTime.UtcNow.AddHours(1)
        );

        Assert.Throws<SecurityTokenInvalidIssuerException>(() =>
            ValidateToken(token, TestJwtSecret, $"{TestSupabaseUrl}/auth/v1"));
    }

    [Fact]
    public void TokenWithWrongAudience_FailsJwtValidation()
    {
        var token = BuildToken(
            secret: TestJwtSecret,
            issuer: $"{TestSupabaseUrl}/auth/v1",
            audience: "anon",
            notBefore: DateTime.UtcNow.AddHours(-1),
            expiry: DateTime.UtcNow.AddHours(1)
        );

        Assert.Throws<SecurityTokenInvalidAudienceException>(() =>
            ValidateToken(token, TestJwtSecret, $"{TestSupabaseUrl}/auth/v1"));
    }

    // ── AuthException tests ───────────────────────────────────────────────

    [Fact]
    public void AuthException_StoresStatusCode()
    {
        var ex = new AuthException("Unauthorized", 401);

        Assert.Equal(401, ex.StatusCode);
        Assert.Equal("Unauthorized", ex.Message);
    }

    // ── DTOs ──────────────────────────────────────────────────────────────

    [Fact]
    public void RegisterRequest_StoresBusinessNameEmailAndPassword()
    {
        var req = new RegisterRequest("Acme Corp", "boon.quitoriano@gmail.com", "P@ssw0rd!");

        Assert.Equal("Acme Corp", req.BusinessName);
        Assert.Equal("boon.quitoriano@gmail.com", req.Email);
        Assert.Equal("P@ssw0rd!", req.Password);
    }

    [Fact]
    public void AuthResponse_MapsCorrectly()
    {
        var user = new UserDto("uid-123", "boon.quitoriano@gmail.com", DateTime.UtcNow);
        var response = new AuthResponse("tok", "bearer", 3600, "ref", user);

        Assert.Equal("tok", response.AccessToken);
        Assert.Equal(3600, response.ExpiresIn);
        Assert.Equal("uid-123", response.User.Id);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static string BuildToken(
        string secret,
        string issuer,
        string audience,
        DateTime notBefore,
        DateTime expiry,
        IEnumerable<Claim>? claims = null)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var handler = new JwtSecurityTokenHandler();

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore,
            Expires = expiry,
            SigningCredentials = creds,
            Subject = claims is not null ? new ClaimsIdentity(claims) : null
        };

        return handler.WriteToken(handler.CreateToken(descriptor));
    }

    private static ClaimsPrincipal ValidateToken(string token, string secret, string issuer)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(secret));
        var handler = new JwtSecurityTokenHandler();

        var parameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key,
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = "authenticated",
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        return handler.ValidateToken(token, parameters, out _);
    }
}
