using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public class AuthService(
    HttpClient httpClient,
    IConfiguration configuration,
    DapperContext dapperContext,
    ILogger<AuthService> logger) : IAuthService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // ── Register ────────────────────────────────────────────────────────────

    public async Task<RegisterResponse> RegisterAsync(RegisterRequest request)
    {
        // 1. Create the Supabase auth user
        var payload = new
        {
            email    = request.Email,
            password = request.Password,
            data     = new { business_name = request.BusinessName }
        };

        JsonElement supabaseUser = await PostToGoTrueAsync("/auth/v1/signup", payload);

        // Extract the new user's ID — Supabase returns the user at root on signup
        var userEl = supabaseUser.TryGetProperty("user", out var u) ? u : supabaseUser;
        var ownerId = Guid.Parse(userEl.GetProperty("id").GetString()!);

        // 2. Insert the tenant row via Dapper
        // TODO: if Dapper insert fails, the Supabase auth user is left orphaned.
        //       A future improvement should call Supabase admin API to delete the user on failure.
        var tenantId  = Guid.NewGuid();
        var slug      = GenerateSlug(request.BusinessName, tenantId);
        var now       = DateTime.UtcNow;

        const string sql = """
            INSERT INTO tenants (id, name, slug, owner_id, default_currency, is_active, created_at, updated_at)
            VALUES (@Id, @Name, @Slug, @OwnerId, @DefaultCurrency, TRUE, @CreatedAt, @UpdatedAt)
            """;

        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(sql, new
        {
            Id              = tenantId,
            Name            = request.BusinessName,
            Slug            = slug,
            OwnerId         = ownerId,
            DefaultCurrency = "PHP",
            CreatedAt       = now,
            UpdatedAt       = now
        });

        logger.LogInformation(
            "Tenant {TenantId} created for owner {OwnerId} ({Email})",
            tenantId, ownerId, request.Email);

        return new RegisterResponse(tenantId, "Registration successful. Please verify your email.");
    }

    // ── Login ────────────────────────────────────────────────────────────────

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        var payload = new
        {
            email    = request.Email,
            password = request.Password
        };

        var response = await PostToGoTrueAsync("/auth/v1/token?grant_type=password", payload);
        return MapToAuthResponse(response);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private async Task<JsonElement> PostToGoTrueAsync(string path, object payload)
    {
        var supabaseUrl = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var anonKey = configuration["SUPABASE_ANON_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_ANON_KEY is not configured.");

        var json    = JsonSerializer.Serialize(payload, JsonOptions);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}{path}");
        requestMessage.Content = content;
        requestMessage.Headers.Add("apikey", anonKey);
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

        var httpResponse = await httpClient.SendAsync(requestMessage);
        var body         = await httpResponse.Content.ReadAsStringAsync();

        if (!httpResponse.IsSuccessStatusCode)
        {
            var error   = JsonSerializer.Deserialize<JsonElement>(body);
            var message = error.TryGetProperty("msg", out var msg)     ? msg.GetString()
                        : error.TryGetProperty("message", out var m)   ? m.GetString()
                        : "Authentication failed.";

            // Supabase returns HTTP 422 for "User already registered" — map to 409 Conflict.
            var statusCode = (int)httpResponse.StatusCode;
            if (statusCode == 422 &&
                message?.Contains("already registered", StringComparison.OrdinalIgnoreCase) == true)
            {
                statusCode = 409;
            }

            throw new AuthException(message ?? "Authentication failed.", statusCode);
        }

        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static AuthResponse MapToAuthResponse(JsonElement root)
    {
        var userEl = root.TryGetProperty("user", out var u) ? u : root;

        return new AuthResponse(
            AccessToken:  root.GetProperty("access_token").GetString()!,
            TokenType:    root.TryGetProperty("token_type", out var tt) ? tt.GetString()! : "bearer",
            ExpiresIn:    root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600,
            RefreshToken: root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null,
            User: new UserDto(
                Id:        userEl.GetProperty("id").GetString()!,
                Email:     userEl.GetProperty("email").GetString()!,
                CreatedAt: userEl.TryGetProperty("created_at", out var ca)
                               ? ca.GetDateTime()
                               : DateTime.UtcNow
            )
        );
    }

    /// <summary>
    /// Generates a URL-safe slug from a business name.
    /// Appends the first 6 chars of the tenant ID to guarantee DB uniqueness.
    /// </summary>
    private static string GenerateSlug(string businessName, Guid tenantId)
    {
        var base64 = Convert.ToBase64String(tenantId.ToByteArray())
            .Replace("/", "").Replace("+", "").Replace("=", "");

        var slug = businessName.ToLowerInvariant();
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\s-]", "");
        slug = System.Text.RegularExpressions.Regex.Replace(slug, @"\s+", "-");
        slug = slug.Trim('-');
        if (slug.Length > 60) slug = slug[..60].TrimEnd('-');

        return $"{slug}-{base64[..6]}";
    }
}

public class AuthException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
