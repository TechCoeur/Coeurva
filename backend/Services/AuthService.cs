using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coeurva.Api.DTOs.Auth;

namespace Coeurva.Api.Services;

public class AuthService(HttpClient httpClient, IConfiguration configuration) : IAuthService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request)
    {
        var payload = new
        {
            email = request.Email,
            password = request.Password,
            data = new { full_name = request.FullName }
        };

        var response = await PostToGoTrueAsync("/auth/v1/signup", payload);
        return MapToAuthResponse(response);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        var payload = new
        {
            email = request.Email,
            password = request.Password
        };

        var response = await PostToGoTrueAsync("/auth/v1/token?grant_type=password", payload);
        return MapToAuthResponse(response);
    }

    private async Task<JsonElement> PostToGoTrueAsync(string path, object payload)
    {
        var supabaseUrl = configuration["SUPABASE_URL"]
            ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
        var anonKey = configuration["SUPABASE_ANON_KEY"]
            ?? throw new InvalidOperationException("SUPABASE_ANON_KEY is not configured.");

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, $"{supabaseUrl}{path}");
        requestMessage.Content = content;
        requestMessage.Headers.Add("apikey", anonKey);
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

        var response = await httpClient.SendAsync(requestMessage);
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            var error = JsonSerializer.Deserialize<JsonElement>(body);
            var message = error.TryGetProperty("msg", out var msg) ? msg.GetString()
                        : error.TryGetProperty("message", out var m) ? m.GetString()
                        : "Authentication failed.";
            throw new AuthException(message ?? "Authentication failed.", (int)response.StatusCode);
        }

        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static AuthResponse MapToAuthResponse(JsonElement root)
    {
        // Supabase returns the user either at root (signup) or nested under "user" (token)
        var userEl = root.TryGetProperty("user", out var u) ? u : root;

        return new AuthResponse(
            AccessToken: root.GetProperty("access_token").GetString()!,
            TokenType: root.TryGetProperty("token_type", out var tt) ? tt.GetString()! : "bearer",
            ExpiresIn: root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600,
            RefreshToken: root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null,
            User: new UserDto(
                Id: userEl.GetProperty("id").GetString()!,
                Email: userEl.GetProperty("email").GetString()!,
                CreatedAt: userEl.TryGetProperty("created_at", out var ca)
                    ? ca.GetDateTime()
                    : DateTime.UtcNow
            )
        );
    }
}

public class AuthException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
