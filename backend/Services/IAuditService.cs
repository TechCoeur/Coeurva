using Coeurva.Api.Entities;

namespace Coeurva.Api.Services;

public record AuditEntry(
    string Action,
    string EntityType,
    Guid EntityId,
    object? BeforeSnapshot = null,
    object? AfterSnapshot = null);

public interface IAuditService
{
    Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
        int page,
        int pageSize,
        Guid? userId = null,
        string? entityType = null,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default);
}
