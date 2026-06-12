using Coeurva.Api.Authorization;
using Coeurva.Api.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers.Admin;

public record TenantSearchResult(
    Guid TenantId,
    string BusinessName,
    string? OwnerEmail,
    string? PlanTier,
    bool IsActive,
    DateTime CreatedAt,
    int UserCount);

public record TenantProfileResult(
    Guid TenantId,
    string BusinessName,
    string? OwnerEmail,
    bool IsActive,
    string? SuspensionReason,
    DateTime? SuspendedAt,
    DateTime CreatedAt,
    // subscription
    string? PlanTier,
    string? PayMongoSubscriptionId,
    string? SubscriptionStatus,
    DateTime? NextBillingDate,
    decimal? NextBillingAmountPhp,
    // usage
    int UserCount,
    int SeatLimit,
    int InvoiceCount);

public record PlanHistoryEntry(
    string PlanTier,
    DateTime StartedAt,
    DateTime? EndedAt);

public record BillingTransactionEntry(
    Guid TransactionId,
    decimal AmountPhp,
    string Status,
    DateTime ProcessedAt,
    string? PayMongoPaymentId);

public record TenantUserEntry(
    Guid UserId,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    DateTime? LastLoginAt,
    DateTime CreatedAt);

[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.AdminOnly)]
public class AdminTenantsController(DapperContext dapperContext) : ControllerBase
{
    [HttpGet("tenants")]
    public async Task<IActionResult> SearchTenants([FromQuery] string? q)
    {
        if (string.IsNullOrWhiteSpace(q))
            return BadRequest(new { error = "Query parameter 'q' is required." });

        var isUuid = Guid.TryParse(q, out var tenantId);

        using var conn = dapperContext.CreateConnection();

        var results = await conn.QueryAsync<TenantSearchResult>(
            """
            SELECT
                t.id                                    AS TenantId,
                t.name                                  AS BusinessName,
                u.email                                 AS OwnerEmail,
                s.plan_tier                             AS PlanTier,
                t.is_active                             AS IsActive,
                t.created_at                            AS CreatedAt,
                COUNT(DISTINCT tu.user_id)::int         AS UserCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            WHERE
                (@IsUuid AND t.id = @TenantId)
                OR (NOT @IsUuid AND (
                    t.name ILIKE @Pattern
                    OR u.email ILIKE @Pattern
                ))
            GROUP BY t.id, t.name, t.is_active, t.created_at, u.email, s.plan_tier
            ORDER BY t.created_at DESC
            LIMIT 50
            """,
            new
            {
                IsUuid = isUuid,
                TenantId = isUuid ? tenantId : Guid.Empty,
                Pattern = $"%{q}%",
            });

        return Ok(results);
    }

    [HttpGet("tenants/{tenantId:guid}")]
    public async Task<IActionResult> GetTenantProfile(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();

        var profile = await conn.QuerySingleOrDefaultAsync<TenantProfileResult>(
            """
            SELECT
                t.id                                        AS TenantId,
                t.name                                      AS BusinessName,
                u.email                                     AS OwnerEmail,
                t.is_active                                 AS IsActive,
                t.suspension_reason                         AS SuspensionReason,
                t.suspended_at                              AS SuspendedAt,
                t.created_at                                AS CreatedAt,
                s.plan_tier                                 AS PlanTier,
                s.paymongo_subscription_id                  AS PayMongoSubscriptionId,
                s.status                                    AS SubscriptionStatus,
                s.next_billing_date                         AS NextBillingDate,
                s.next_billing_amount_php                   AS NextBillingAmountPhp,
                COUNT(DISTINCT tu.user_id)::int             AS UserCount,
                20                                          AS SeatLimit,
                COUNT(DISTINCT i.id)::int                   AS InvoiceCount
            FROM public.tenants t
            LEFT JOIN auth.users u ON u.id = t.owner_id
            LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
            LEFT JOIN public.tenant_users tu ON tu.tenant_id = t.id AND tu.is_active = true
            LEFT JOIN public.invoices i ON i.tenant_id = t.id AND i.is_deleted = false
            WHERE t.id = @TenantId
            GROUP BY t.id, t.name, t.is_active, t.suspension_reason, t.suspended_at,
                     t.created_at, u.email, s.plan_tier, s.paymongo_subscription_id,
                     s.status, s.next_billing_date, s.next_billing_amount_php
            """,
            new { TenantId = tenantId });

        if (profile is null)
            return NotFound(new { error = "Tenant not found." });

        var planHistory = await conn.QueryAsync<PlanHistoryEntry>(
            """
            SELECT plan_tier AS PlanTier, started_at AS StartedAt, ended_at AS EndedAt
            FROM public.tenant_plan_history
            WHERE tenant_id = @TenantId
            ORDER BY started_at DESC
            """,
            new { TenantId = tenantId });

        var recentBilling = await conn.QueryAsync<BillingTransactionEntry>(
            """
            SELECT
                id              AS TransactionId,
                amount_php      AS AmountPhp,
                status          AS Status,
                processed_at    AS ProcessedAt,
                paymongo_payment_id AS PayMongoPaymentId
            FROM public.tenant_billing_transactions
            WHERE tenant_id = @TenantId
            ORDER BY processed_at DESC
            LIMIT 12
            """,
            new { TenantId = tenantId });

        return Ok(new
        {
            profile,
            planHistory,
            recentBilling,
        });
    }

    [HttpGet("tenants/{tenantId:guid}/users")]
    public async Task<IActionResult> GetTenantUsers(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var users = await conn.QueryAsync<TenantUserEntry>(
            """
            SELECT
                tu.user_id              AS UserId,
                pu.full_name            AS FullName,
                pu.email                AS Email,
                CASE tu.role
                    WHEN 3 THEN 'Owner'
                    WHEN 2 THEN 'Accountant'
                    WHEN 1 THEN 'Staff'
                    ELSE 'Viewer'
                END                     AS Role,
                tu.is_active            AS IsActive,
                au.last_sign_in_at      AS LastLoginAt,
                tu.created_at           AS CreatedAt
            FROM public.tenant_users tu
            JOIN public.users pu ON pu.id = tu.user_id
            LEFT JOIN auth.users au ON au.id = tu.user_id
            WHERE tu.tenant_id = @TenantId
            ORDER BY tu.role DESC, tu.created_at ASC
            """,
            new { TenantId = tenantId });

        return Ok(users);
    }

    // Note: user management actions (deactivation, role changes) are intentionally absent from
    // admin portal v1 — tenant owners manage their own users. Admin portal is investigative only.

    [HttpGet("tenants/{tenantId:guid}/payments")]
    public async Task<IActionResult> GetTenantPayments(
        Guid tenantId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (pageSize > 100) pageSize = 100;
        var offset = (page - 1) * pageSize;

        using var conn = dapperContext.CreateConnection();

        var exists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM public.tenants WHERE id = @TenantId)",
            new { TenantId = tenantId });

        if (!exists)
            return NotFound(new { error = "Tenant not found." });

        var total = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM public.tenant_billing_transactions WHERE tenant_id = @TenantId",
            new { TenantId = tenantId });

        var rows = await conn.QueryAsync<BillingTransactionEntry>(
            """
            SELECT
                id              AS TransactionId,
                amount_php      AS AmountPhp,
                status          AS Status,
                processed_at    AS ProcessedAt,
                paymongo_payment_id AS PayMongoPaymentId
            FROM public.tenant_billing_transactions
            WHERE tenant_id = @TenantId
            ORDER BY processed_at DESC
            LIMIT @PageSize OFFSET @Offset
            """,
            new { TenantId = tenantId, PageSize = pageSize, Offset = offset });

        return Ok(new
        {
            total,
            page,
            pageSize,
            items = rows,
        });
    }
}
