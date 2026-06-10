using Coeurva.Api.Entities;

namespace Coeurva.Api.Services;

public enum AuditAction
{
    Created,
    Updated,
    Deleted,
    SoftDeleted
}

public interface IAuditService
{
    Task LogAsync(
        AuditAction action,
        string entityName,
        string entityId,
        object? oldValues = null,
        object? newValues = null,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
        int page,
        int pageSize,
        string? entityName = null,
        string? entityId = null,
        AuditAction? action = null,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default);
}
