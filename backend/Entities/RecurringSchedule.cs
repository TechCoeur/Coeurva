namespace Coeurva.Api.Entities;

public class RecurringSchedule
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TemplateInvoiceId { get; set; }
    public string Frequency { get; set; } = "monthly";
    public DateOnly NextRunDate { get; set; }
    public string Status { get; set; } = "active";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
