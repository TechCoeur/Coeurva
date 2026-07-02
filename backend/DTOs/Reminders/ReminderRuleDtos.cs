using FluentValidation;

namespace Coeurva.Api.DTOs.Reminders;

public record CreateReminderRuleRequest(int DaysOffset, bool IsEnabled = true);

public record UpdateReminderRuleRequest(int? DaysOffset, bool? IsEnabled);

public record ReminderRuleResponse(
    Guid Id,
    int DaysOffset,
    bool IsEnabled,
    DateTimeOffset CreatedAt);

public class CreateReminderRuleRequestValidator : AbstractValidator<CreateReminderRuleRequest>
{
    public CreateReminderRuleRequestValidator()
    {
        RuleFor(x => x.DaysOffset).InclusiveBetween(-365, 365);
    }
}

public class UpdateReminderRuleRequestValidator : AbstractValidator<UpdateReminderRuleRequest>
{
    public UpdateReminderRuleRequestValidator()
    {
        RuleFor(x => x.DaysOffset).InclusiveBetween(-365, 365).When(x => x.DaysOffset is not null);
    }
}
