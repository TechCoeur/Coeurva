namespace Coeurva.Api.Entities;

public class TenantBillingTransaction
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string? PayMongoPaymentId { get; set; }
    public decimal AmountPhp { get; set; }
    public string Status { get; set; } = "paid";
    public DateTime ProcessedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
