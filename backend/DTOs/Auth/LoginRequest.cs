using System.ComponentModel.DataAnnotations;

namespace Coeurva.Api.DTOs.Auth;

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password
);
