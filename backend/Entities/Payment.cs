namespace Coeurva.Api.Entities;

public class Payment : SoftDeletableEntity
{
    public string ReferenceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public Guid? SubAccountId { get; set; }
    public Guid? InvoiceId { get; set; }
    public decimal FxRate { get; set; } = 1m;
    public decimal ForeignAmount { get; set; }
    public string PaymentType { get; set; } = "offline";
    public string? Method { get; set; }
    public string? Notes { get; set; }
    public string? Currency { get; set; }
    public string? Provider { get; set; }
    public string? ProviderPaymentId { get; set; }
    public Guid? RecordedBy { get; set; }
}
