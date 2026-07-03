using FluentValidation;

namespace Coeurva.Api.DTOs.Clients;

public record CreateClientRequest(string Name, string? Email, string? Phone, string? Address, string? Tin, string? Notes);

public record UpdateClientRequest(string? Name, string? Email, string? Phone, string? Address, string? Tin, string? Notes, bool? Archive);

public record ClientResponse(
    Guid Id,
    string Name,
    string? Email,
    string? Phone,
    string? Address,
    string? Tin,
    string? Notes,
    DateTimeOffset CreatedAt);

public record ClientListItemResponse(Guid Id, string Name, string? Email, string? Phone, string? Tin, decimal Outstanding);

public record ClientListResponse(IReadOnlyList<ClientListItemResponse> Items, int Total, int Page, int Limit);

public record ClientInvoiceSummary(int InvoiceCount, decimal TotalBilled, decimal TotalPaid, decimal Outstanding);

public record ClientInvoiceHistoryItem(Guid Id, string InvoiceNumber, string Status, string Currency, decimal Amount, DateTimeOffset IssuedDate, DateTimeOffset? DueDate);

public record ClientDetailResponse(
    Guid Id,
    string Name,
    string? Email,
    string? Phone,
    string? Address,
    string? Tin,
    string? Notes,
    DateTimeOffset CreatedAt,
    ClientInvoiceSummary Summary,
    IReadOnlyList<ClientInvoiceHistoryItem> Invoices);

public class CreateClientRequestValidator : AbstractValidator<CreateClientRequest>
{
    public CreateClientRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(255);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

public class UpdateClientRequestValidator : AbstractValidator<UpdateClientRequest>
{
    public UpdateClientRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(255).When(x => x.Archive != true);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}
