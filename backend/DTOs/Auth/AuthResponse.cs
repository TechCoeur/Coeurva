namespace Coeurva.Api.DTOs.Auth;

public record AuthResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string? RefreshToken,
    UserDto User
);

public record UserDto(
    string Id,
    string Email,
    DateTime CreatedAt
);
