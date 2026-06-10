namespace Coeurva.Api.Entities;

public class ExpenseRecord : SoftDeletableEntity
{
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTimeOffset ExpenseDate { get; set; }
    public Guid? SubAccountId { get; set; }
}
