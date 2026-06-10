using FluentValidation;

namespace Coeurva.Api.DTOs.Settings;

public record UpdateProfileRequest(
    string BusinessName,
    string? Tin,
    string? Address,
    string? Phone,
    string? Email,
    string DefaultCurrency);

public class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    private static readonly HashSet<string> ValidCurrencies =
    [
        "PHP", "USD", "EUR", "GBP", "JPY", "SGD", "AUD", "CAD", "HKD", "CNY"
    ];

    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.BusinessName)
            .NotEmpty().WithMessage("Business name is required.")
            .MaximumLength(200);

        RuleFor(x => x.Tin)
            .MaximumLength(50).When(x => x.Tin is not null);

        RuleFor(x => x.Address)
            .MaximumLength(500).When(x => x.Address is not null);

        RuleFor(x => x.Phone)
            .MaximumLength(30).When(x => x.Phone is not null);

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Invalid email address.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.DefaultCurrency)
            .NotEmpty()
            .Must(c => ValidCurrencies.Contains(c)).WithMessage("Unsupported currency code.");
    }
}
