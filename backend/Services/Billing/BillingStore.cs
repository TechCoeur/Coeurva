using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services.Billing;

public sealed record BillingSnapshot(SubscriptionState State, string? OverrideTier, DateTime? OverrideExpiresAt, decimal? NextAmountPhp);

public interface IBillingStore
{
    Task<BillingSnapshot> GetAsync(Guid tenantId);
    Task SetCancelAtPeriodEndAsync(Guid tenantId, bool cancel);
    /// <summary>Applies a verified event once. Returns Applied/Ignored/Stale, or null when the event id was already processed.</summary>
    Task<EventOutcome?> ApplyEventAsync(Guid tenantId, BillingEvent e, decimal? amountPhp);
    Task<IReadOnlyList<BillingHistoryRow>> GetHistoryAsync(Guid tenantId);
}

public sealed class BillingHistoryRow
{
    public string EventType { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public string? PlanTier { get; set; }
    public decimal? AmountPhp { get; set; }
    public string Outcome { get; set; } = "";
}

public sealed class BillingStore(DapperContext dapperContext) : IBillingStore
{
    private sealed class Row
    {
        public string PlanTier { get; set; } = "free";
        public string Status { get; set; } = "active";
        public DateTime? CurrentPeriodEnd { get; set; }
        public DateTime? NextBillingDate { get; set; }
        public decimal? NextBillingAmountPhp { get; set; }
        public bool CancelAtPeriodEnd { get; set; }
        public DateTime? PastDueSince { get; set; }
        public DateTime? LastEventAt { get; set; }
        public string? OverrideTier { get; set; }
        public DateTime? OverrideExpiresAt { get; set; }
    }

    private const string Select = """
        SELECT COALESCE(s.plan_tier, 'free') AS PlanTier, COALESCE(s.status, 'active') AS Status, s.current_period_end AS CurrentPeriodEnd,
               s.next_billing_date AS NextBillingDate, s.next_billing_amount_php AS NextBillingAmountPhp,
               COALESCE(s.cancel_at_period_end, false) AS CancelAtPeriodEnd, s.past_due_since AS PastDueSince, s.last_event_at AS LastEventAt,
               t.plan_override_tier AS OverrideTier, t.plan_override_expires_at AS OverrideExpiresAt
        FROM public.tenants t LEFT JOIN public.tenant_subscriptions s ON s.tenant_id = t.id
        WHERE t.id = @TenantId
        """;

    public async Task<BillingSnapshot> GetAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        var r = await conn.QuerySingleOrDefaultAsync<Row>(Select, new { TenantId = tenantId }) ?? new Row();
        return new BillingSnapshot(
            new SubscriptionState(r.PlanTier, r.Status, r.CurrentPeriodEnd ?? r.NextBillingDate, r.CancelAtPeriodEnd, r.PastDueSince, r.LastEventAt),
            r.OverrideTier, r.OverrideExpiresAt, r.NextBillingAmountPhp);
    }

    public async Task SetCancelAtPeriodEndAsync(Guid tenantId, bool cancel)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync("UPDATE public.tenant_subscriptions SET cancel_at_period_end = @Cancel, updated_at = now() WHERE tenant_id = @TenantId", new { TenantId = tenantId, Cancel = cancel });
    }

    public async Task<EventOutcome?> ApplyEventAsync(Guid tenantId, BillingEvent e, decimal? amountPhp)
    {
        using var conn = (Npgsql.NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Unique ledger first: a replayed event id inserts nothing and changes nothing (AC-B-2).
        var inserted = await conn.ExecuteAsync(
            "INSERT INTO public.billing_events (id, tenant_id, provider_event_id, event_type, occurred_at, outcome, plan_tier, amount_php) VALUES (@Id, @TenantId, @EventId, @Type, @OccurredAt, 'pending', @Plan, @Amount) ON CONFLICT (provider_event_id) DO NOTHING",
            new { Id = Guid.NewGuid(), TenantId = tenantId, e.EventId, e.Type, e.OccurredAt, Plan = e.PlanTier, Amount = amountPhp }, tx);
        if (inserted == 0) return null;

        var row = await conn.QuerySingleOrDefaultAsync<Row>(Select.Replace("WHERE t.id", "WHERE t.id") + " FOR UPDATE OF t", new { TenantId = tenantId }, tx);
        if (row is null) { await tx.RollbackAsync(); return EventOutcome.Ignored; }

        var state = new SubscriptionState(row.PlanTier, row.Status, row.CurrentPeriodEnd ?? row.NextBillingDate, row.CancelAtPeriodEnd, row.PastDueSince, row.LastEventAt);
        var (next, outcome) = BillingRules.Apply(state, e);
        if (outcome == EventOutcome.Applied)
            await conn.ExecuteAsync(
                """
                INSERT INTO public.tenant_subscriptions (id, tenant_id, plan_tier, status, current_period_end, cancel_at_period_end, past_due_since, last_event_at, created_at, updated_at)
                VALUES (gen_random_uuid(), @TenantId, @Plan, @Status, @End, @Cancel, @PastDue, @Last, now(), now())
                ON CONFLICT (tenant_id) DO UPDATE SET plan_tier = @Plan, status = @Status, current_period_end = @End, cancel_at_period_end = @Cancel,
                    past_due_since = @PastDue, last_event_at = @Last, updated_at = now()
                """,
                new { TenantId = tenantId, Plan = next.PlanTier, next.Status, End = next.CurrentPeriodEnd, Cancel = next.CancelAtPeriodEnd, PastDue = next.PastDueSince, Last = next.LastEventAt }, tx);

        await conn.ExecuteAsync("UPDATE public.billing_events SET outcome = @Outcome WHERE provider_event_id = @EventId", new { Outcome = outcome.ToString().ToLowerInvariant(), e.EventId }, tx);
        await tx.CommitAsync();
        return outcome;
    }

    public async Task<IReadOnlyList<BillingHistoryRow>> GetHistoryAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        return (await conn.QueryAsync<BillingHistoryRow>(
            "SELECT event_type AS EventType, occurred_at AS OccurredAt, plan_tier AS PlanTier, amount_php AS AmountPhp, outcome AS Outcome FROM public.billing_events WHERE tenant_id = @TenantId ORDER BY occurred_at DESC LIMIT 100",
            new { TenantId = tenantId })).ToList();
    }
}
