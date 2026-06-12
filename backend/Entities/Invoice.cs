namespace Coeurva.Api.Entities;

public class Invoice : SoftDeletableEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal OutstandingBalance { get; set; }
    public string Status { get; set; } = "draft";
    public string Currency { get; set; } = "PHP";
    public DateTimeOffset IssuedDate { get; set; }
    public DateTimeOffset? DueDate { get; set; }
    public string? ChainHash { get; set; }
    public Guid? SubAccountId { get; set; }
    public Guid? ClientId { get; set; }
}
