using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Services;

public class AuditService(
    AppDbContext db,
    ITenantContext tenantContext,
    IHttpContextAccessor httpContextAccessor,
    ILogger<AuditService> logger) : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public async Task LogAsync(
        AuditAction action,
        string entityName,
        string entityId,
        object? oldValues = null,
        object? newValues = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = GetCurrentUserId();
            var ipAddress = GetClientIpAddress();

            var entry = new AuditLog
            {
                TenantId   = tenantContext.TenantId,
                UserId     = userId,
                Action     = action.ToString(),
                EntityName = entityName,
                EntityId   = entityId,
                OldValues  = oldValues is null ? null : JsonSerializer.Serialize(oldValues, JsonOptions),
                NewValues  = newValues is null ? null : JsonSerializer.Serialize(newValues, JsonOptions),
                IpAddress  = ipAddress,
                CreatedAt  = DateTime.UtcNow
            };

            db.AuditLogs.Add(entry);
            await db.SaveChangesAsync(cancellationToken);

            logger.LogDebug("Audit: {Action} {EntityName} {EntityId} by {UserId}",
                action, entityName, entityId, userId);
        }
        catch (Exception ex)
        {
            // Audit failures must never break the main operation
            logger.LogError(ex, "Failed to write audit log for {Action} {EntityName} {EntityId}",
                action, entityName, entityId);
        }
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
        int page,
        int pageSize,
        string? entityName = null,
        string? entityId = null,
        AuditAction? action = null,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId;

        var query = db.AuditLogs
            .Where(a => a.TenantId == tenantId)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(entityName))
            query = query.Where(a => a.EntityName == entityName);

        if (!string.IsNullOrWhiteSpace(entityId))
            query = query.Where(a => a.EntityId == entityId);

        if (action.HasValue)
            query = query.Where(a => a.Action == action.Value.ToString());

        if (from.HasValue)
            query = query.Where(a => a.CreatedAt >= from.Value);

        if (to.HasValue)
            query = query.Where(a => a.CreatedAt <= to.Value);

        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private Guid? GetCurrentUserId()
    {
        var sub = httpContextAccessor.HttpContext?.User
            .FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContextAccessor.HttpContext?.User.FindFirstValue("sub");

        return Guid.TryParse(sub, out var id) ? id : null;
    }

    private string? GetClientIpAddress()
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null) return null;

        // Respect X-Forwarded-For when behind Render's proxy
        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
            return forwarded.Split(',')[0].Trim();

        return context.Connection.RemoteIpAddress?.ToString();
    }
}
