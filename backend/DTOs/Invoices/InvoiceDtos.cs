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
    List<CreateInvoiceLineRequest> Lines);

public record UpdateInvoiceLineRequest(string Description, decimal Quantity, decimal UnitPrice);

public record UpdateInvoiceRequest(
    Guid ClientId,
    string Currency,
    decimal TaxRate,
    decimal DiscountAmount,
    DateTimeOffset? DueDate,
    string? Notes,
    List<UpdateInvoiceLineRequest> Lines);

public record InvoiceLineItemResponse(Guid Id, string Description, decimal Quantity, decimal UnitPrice, decimal Amount);

public record SendInvoiceRequest(string? Message);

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
    DateTimeOffset UpdatedAt);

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
        RuleForEach(x => x.Lines).SetValidator(new UpdateInvoiceLineRequestValidator());
    }
}
