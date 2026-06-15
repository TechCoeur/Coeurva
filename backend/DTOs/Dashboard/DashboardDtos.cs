namespace Coeurva.Api.DTOs.Dashboard;

public record DashboardSummaryDto(
    long RevenueMtdCentavos,
    long OutstandingCentavos,
    long OverdueCentavos,
    int OverdueCount,
    int PaidMtd,
    int ClientCount,
    decimal OutstandingTotal);

public record OverdueAlertDto(
    Guid InvoiceId,
    string InvoiceNumber,
    string? ClientName,
    decimal Amount,
    string Currency,
    DateTimeOffset? DueDate,
    int DaysOverdue);

public record RevenueTrendPointDto(string Month, long RevenueCentavos);

public record ActivityItemDto(
    string EventType,
    string Description,
    decimal Amount,
    string? Currency,
    Guid EntityId,
    string EntityType,
    DateTimeOffset CreatedAt);
