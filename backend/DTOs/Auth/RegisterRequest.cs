using FluentValidation;

namespace Coeurva.Api.DTOs.Auth;

public record RegisterRequest(
    string BusinessName,
    string Email,
    string Password
);

public class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.BusinessName)
            .NotEmpty().WithMessage("Business name is required.")
            .MaximumLength(255).WithMessage("Business name must not exceed 255 characters.");

        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.");

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Password is required.")
            .MinimumLength(8).WithMessage("Password must be at least 8 characters.")
            .Matches(@"\d").WithMessage("Password must contain at least one number.")
            .Matches(@"[^A-Za-z0-9]").WithMessage("Password must contain at least one special character.");
    }
}
