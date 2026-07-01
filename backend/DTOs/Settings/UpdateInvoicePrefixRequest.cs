using FluentValidation;

namespace Coeurva.Api.DTOs.Settings;

public record UpdateInvoicePrefixRequest(string Prefix);

public class UpdateInvoicePrefixRequestValidator : AbstractValidator<UpdateInvoicePrefixRequest>
{
    public UpdateInvoicePrefixRequestValidator()
    {
        RuleFor(x => x.Prefix)
            .NotEmpty().WithMessage("Prefix is required.")
            .MaximumLength(10).WithMessage("Prefix must be 10 characters or fewer.")
            .Matches("^[A-Z0-9]+$").WithMessage("Prefix must contain only uppercase letters and numbers.");
    }
}
