using FluentValidation;

namespace Coeurva.Api.DTOs.Recurring;

public record CreateRecurringScheduleRequest(
    Guid TemplateInvoiceId,
    string Frequency,
    DateOnly NextRunDate);

public record UpdateRecurringScheduleRequest(
    string? Status,
    string? Frequency);

public record RecurringScheduleResponse(
    Guid Id,
    Guid TemplateInvoiceId,
    string? ClientName,
    string Frequency,
    DateOnly NextRunDate,
    string Status,
    DateTimeOffset CreatedAt);

public class CreateRecurringScheduleRequestValidator : AbstractValidator<CreateRecurringScheduleRequest>
{
    public CreateRecurringScheduleRequestValidator()
    {
        RuleFor(x => x.TemplateInvoiceId).NotEmpty();
        RuleFor(x => x.Frequency).Must(f => f is "weekly" or "monthly" or "quarterly" or "annually")
            .WithMessage("Frequency must be one of: weekly, monthly, quarterly, annually.");
        RuleFor(x => x.NextRunDate).NotEqual(default(DateOnly));
    }
}

public class UpdateRecurringScheduleRequestValidator : AbstractValidator<UpdateRecurringScheduleRequest>
{
    public UpdateRecurringScheduleRequestValidator()
    {
        RuleFor(x => x.Status)
            .Must(s => s is "active" or "paused" or "cancelled")
            .When(x => x.Status is not null)
            .WithMessage("Status must be one of: active, paused, cancelled.");

        RuleFor(x => x.Frequency)
            .Must(f => f is "weekly" or "monthly" or "quarterly" or "annually")
            .When(x => x.Frequency is not null)
            .WithMessage("Frequency must be one of: weekly, monthly, quarterly, annually.");
    }
}
