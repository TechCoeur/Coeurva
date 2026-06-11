using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Services;

public class AuditService(
    DapperContext dapperContext,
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

    public async Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = GetCurrentUserId();
            var ipAddress = GetClientIpAddress();

            using var conn = dapperContext.CreateConnection();
            await conn.ExecuteAsync(
                """
                INSERT INTO audit_logs
                    (id, tenant_id, sub_account_id, user_id, action, entity_type, entity_id,
                     before_snapshot, after_snapshot, ip_address, created_at)
                VALUES
                    (@Id, @TenantId, @SubAccountId, @UserId, @Action, @EntityType, @EntityId,
                     @BeforeSnapshot::jsonb, @AfterSnapshot::jsonb, @IpAddress, @CreatedAt)
                """,
                new
                {
                    Id             = Guid.NewGuid(),
                    TenantId       = tenantContext.TenantId,
                    SubAccountId   = tenantContext.ActiveSubAccountId,
                    UserId         = userId,
                    entry.Action,
                    entry.EntityType,
                    entry.EntityId,
                    BeforeSnapshot = entry.BeforeSnapshot is null ? null : JsonSerializer.Serialize(entry.BeforeSnapshot, JsonOptions),
                    AfterSnapshot  = entry.AfterSnapshot is null ? null : JsonSerializer.Serialize(entry.AfterSnapshot, JsonOptions),
                    IpAddress      = ipAddress,
                    CreatedAt      = DateTime.UtcNow
                });

            logger.LogDebug("Audit: {Action} {EntityType} {EntityId} by {UserId}",
                entry.Action, entry.EntityType, entry.EntityId, userId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write audit log for {Action} {EntityType} {EntityId}",
                entry.Action, entry.EntityType, entry.EntityId);
        }
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
        int page,
        int pageSize,
        Guid? userId = null,
        string? entityType = null,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId;

        var query = db.AuditLogs
            .Where(a => a.TenantId == tenantId)
            .AsQueryable();

        if (userId.HasValue)
            query = query.Where(a => a.UserId == userId);

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(a => a.EntityType == entityType);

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

        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
            return forwarded.Split(',')[0].Trim();

        return context.Connection.RemoteIpAddress?.ToString();
    }
}
