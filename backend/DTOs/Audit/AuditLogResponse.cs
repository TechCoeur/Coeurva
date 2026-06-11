namespace Coeurva.Api.DTOs.Audit;

public record AuditLogResponse(
    Guid Id,
    Guid? TenantId,
    Guid? SubAccountId,
    Guid? UserId,
    string Action,
    string EntityType,
    Guid EntityId,
    string? BeforeSnapshot,
    string? AfterSnapshot,
    string? IpAddress,
    DateTime CreatedAt);
