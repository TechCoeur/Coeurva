namespace Coeurva.Api.Entities;

public class ReminderLog
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid RuleId { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
