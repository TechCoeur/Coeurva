namespace Coeurva.Api.Entities;

public class Payment : SoftDeletableEntity
{
    public string ReferenceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public Guid? SubAccountId { get; set; }
}
