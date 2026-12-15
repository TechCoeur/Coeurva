using FluentValidation;

namespace Coeurva.Api.DTOs.Invoices;

public record CreateInvoiceLineRequest(string Description, decimal Quantity, decimal UnitPrice);

public record CreateInvoiceRequest(
    Guid ClientId,
    string Currency,
    decimal TaxRate,
    decimal DiscountAmount,
    DateTimeOffset? DueDate,
    string? Notes,
    List<CreateInvoiceLineRequest> Lines,
    decimal? FxRateOverride = null)
{
    public string Currency { get; init; } = string.IsNullOrWhiteSpace(Currency) ? "PHP" : Currency;
}

public record UpdateInvoiceLineRequest(string Description, decimal Quantity, decimal UnitPrice);

public record UpdateInvoiceRequest(
    Guid ClientId,
    string Currency,
    decimal TaxRate,
    decimal DiscountAmount,
    DateTimeOffset? DueDate,
    string? Notes,
    List<UpdateInvoiceLineRequest> Lines,
    decimal? FxRateOverride = null);

public record InvoiceLineItemResponse(Guid Id, string Description, decimal Quantity, decimal UnitPrice, decimal Amount);

/// <param name="Resend">True for a deliberate "Resend": bypasses the accidental-duplicate guard (CRVA-91).</param>
public record SendInvoiceRequest(string? Message, bool Resend = false);

public record UpdateInvoiceRemindersRequest(bool RemindersDisabled);

public record InvoiceResponse(
    Guid Id,
    string InvoiceNumber,
    Guid ClientId,
    string? ClientName,
    string Status,
    string Currency,
    decimal Subtotal,
    decimal TaxRate,
    decimal TaxAmount,
    decimal DiscountAmount,
    decimal Amount,
    DateTimeOffset IssuedDate,
    DateTimeOffset? DueDate,
    string? Notes,
    bool RemindersDisabled,
    IReadOnlyList<InvoiceLineItemResponse> Lines,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    decimal? FxRateUsed,
    string? FxRateSource,
    long? PhpEquivalentTotal,
    decimal? FxRateLive = null,
    decimal AmountPaid = 0m,
    decimal OutstandingBalance = 0m);

public record PublicInvoiceResponse(
    Guid Id,
    string InvoiceNumber,
    string Status,
    string Currency,
    decimal Amount,
    DateTimeOffset? DueDate,
    string? BusinessName,
    string? BusinessEmail,
    decimal? FxRateUsed,
    string? FxRateSource,
    long? PhpEquivalentTotal);

public class CreateInvoiceLineRequestValidator : AbstractValidator<CreateInvoiceLineRequest>
{
    public CreateInvoiceLineRequestValidator()
    {
        RuleFor(x => x.Description).NotEmpty();
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0);
    }
}

public class CreateInvoiceRequestValidator : AbstractValidator<CreateInvoiceRequest>
{
    public CreateInvoiceRequestValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.TaxRate).InclusiveBetween(0, 1);
        RuleFor(x => x.DiscountAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("At least one line item is required.");
        RuleForEach(x => x.Lines).SetValidator(new CreateInvoiceLineRequestValidator());
    }
}

public class UpdateInvoiceLineRequestValidator : AbstractValidator<UpdateInvoiceLineRequest>
{
    public UpdateInvoiceLineRequestValidator()
    {
        RuleFor(x => x.Description).NotEmpty();
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0);
    }
}

public class UpdateInvoiceRequestValidator : AbstractValidator<UpdateInvoiceRequest>
{
    public UpdateInvoiceRequestValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.TaxRate).InclusiveBetween(0, 1);
        RuleFor(x => x.DiscountAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("At least one line item is required.");
        RuleFor(x => x.FxRateOverride).GreaterThan(0).When(x => x.FxRateOverride.HasValue);
        RuleForEach(x => x.Lines).SetValidator(new UpdateInvoiceLineRequestValidator());
    }
}
