namespace Coeurva.Api.Entities;

public class ReminderRule
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public int DaysOffset { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
