namespace Coeurva.Api.Entities;

public class Invoice : SoftDeletableEntity
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal OutstandingBalance { get; set; }
    public decimal AmountPaid { get; set; }
    public string Status { get; set; } = "draft";
    public string Currency { get; set; } = "PHP";
    public DateTimeOffset IssuedDate { get; set; }
    public DateTimeOffset? DueDate { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? ChainHash { get; set; }
    public Guid? SubAccountId { get; set; }
    public Guid? ClientId { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal FxRate { get; set; } = 1m;
    public decimal? FxRateUsed { get; set; }
    /// <summary>Live market rate at creation/edit time. Kept alongside FxRateUsed so a manual override never loses the live rate.</summary>
    public decimal? FxRateLive { get; set; }
    public string? FxRateSource { get; set; }
    public long? PhpEquivalentTotal { get; set; }
    public string? Notes { get; set; }
    public Guid? CreatedBy { get; set; }
    public bool RemindersDisabled { get; set; }
    public IReadOnlyList<InvoiceLineItem> LineItems { get; set; } = [];
}
