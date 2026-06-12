namespace Coeurva.Api.DTOs.Dashboard;

public record DashboardSummaryDto(
    long RevenueMtdCentavos,
    long OutstandingCentavos,
    long OverdueCentavos,
    int PaidMtd,
    int ClientCount);

public record RevenueTrendPointDto(string Month, long RevenueCentavos);

public record ActivityItemDto(
    string EventType,
    string Description,
    decimal Amount,
    string? Currency,
    Guid EntityId,
    string EntityType,
    DateTimeOffset CreatedAt);
