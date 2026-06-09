namespace Coeurva.Api.DTOs.Audit;

public record AuditLogResponse(
    Guid Id,
    Guid? TenantId,
    Guid? UserId,
    string Action,
    string EntityName,
    string EntityId,
    string? OldValues,
    string? NewValues,
    string? IpAddress,
    DateTime CreatedAt);

public record AuditLogPageResponse(
    IReadOnlyList<AuditLogResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
