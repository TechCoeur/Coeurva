namespace Coeurva.Api.DTOs.Reports;

/// <summary>
/// Four-bucket AR aging summary.
/// "Current (0–30d)" covers invoices not yet due plus those up to 30 days overdue.
/// </summary>
public record ArAgingBucketSummary(
    long CurrentCentavos,
    long Days31_60Centavos,
    long Days61_90Centavos,
    long Days90PlusCentavos);

public record ArAgingItem(
    Guid InvoiceId,
    string InvoiceNumber,
    string? ClientName,
    DateTimeOffset IssuedDate,
    DateTimeOffset? DueDate,
    string Currency,
    decimal Amount,
    long PhpEquivalentCentavos,
    int DaysOverdue,
    string Bucket);

public record ArAgingResponse(
    ArAgingBucketSummary Summary,
    List<ArAgingItem> Items);

public record BulkRemindRequest(List<Guid> InvoiceIds);
