namespace Coeurva.Api.Entities;

public class Invoice : SoftDeletableEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTimeOffset IssuedDate { get; set; }
    public string? ChainHash { get; set; }
    public Guid? SubAccountId { get; set; }
}
