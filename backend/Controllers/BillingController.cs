using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

public record WebhookPayload(Guid TenantId, string EventId, string Type, string? PlanTier, DateTime OccurredAt, DateTime? PeriodEnd, decimal? AmountPhp);

/// <summary>
/// CRVA-100 tenant billing. The payment provider is undecided (OQ-B1): checkout returns 501 until one is configured, and the
/// webhook endpoint accepts a provider-neutral, HMAC-signed event that a provider adapter will map into. No card data is ever handled here.
/// </summary>
[ApiController]
[Route("api/billing")]
public class BillingController(IBillingStore store, ITenantContext tenantContext, IAuditService auditService, IConfiguration configuration) : ControllerBase
{
    private string? WebhookSecret => configuration["BILLING_WEBHOOK_SECRET"];
    private bool ProviderConfigured => !string.IsNullOrEmpty(configuration["BILLING_PROVIDER"]);

    [HttpGet("subscription")]
    [Authorize(Policy = Policies.ViewerOrAbove)]
    public async Task<IActionResult> GetSubscription()
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var snap = await store.GetAsync(tenantId);
        var now = DateTime.UtcNow;
        var s = snap.State;
        var effective = BillingRules.EffectiveTier(s, snap.OverrideTier, snap.OverrideExpiresAt, now);
        var overrideActive = snap.OverrideTier is { Length: > 0 } && (snap.OverrideExpiresAt is null || snap.OverrideExpiresAt > now);
        return Ok(new
        {
            planTier = s.PlanTier, effectiveTier = effective, status = s.Status, renewsAt = s.CurrentPeriodEnd, cancelAtPeriodEnd = s.CancelAtPeriodEnd,
            nextAmountPhp = snap.NextAmountPhp, pastDueSince = s.PastDueSince, graceEndsAt = BillingRules.GraceEndsAt(s),
            gated = BillingRules.SubscriptionTier(s, now) != s.PlanTier.ToLowerInvariant() && !overrideActive,
            @override = overrideActive ? new { tier = snap.OverrideTier, expiresAt = snap.OverrideExpiresAt } : null,
            providerConfigured = ProviderConfigured,
            plans = BillingRules.Plans,
        });
    }

    [HttpGet("history")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> History()
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        return Ok(await store.GetHistoryAsync(tenantId));
    }

    [HttpPost("checkout")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public IActionResult Checkout([FromBody] PlanCheckoutRequest request)
    {
        if (!BillingRules.IsKnownTier(request.PlanTier) || request.PlanTier.Equals("free", StringComparison.OrdinalIgnoreCase))
            return UnprocessableEntity(new { error = "Choose a paid plan." });
        if (!ProviderConfigured)
            return StatusCode(501, new { code = "provider_not_configured", error = "Online payment isn't available yet. Contact support to change your plan." });
        // Provider adapter (hosted checkout session) plugs in here once OQ-B1 is decided.
        return StatusCode(501, new { code = "provider_not_implemented", error = "Checkout isn't available yet." });
    }

    [HttpPost("cancel")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public Task<IActionResult> Cancel() => SetCancelAsync(true);

    [HttpPost("reactivate")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public Task<IActionResult> Reactivate() => SetCancelAsync(false);

    private async Task<IActionResult> SetCancelAsync(bool cancel)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var snap = await store.GetAsync(tenantId);
        if (snap.State.Status == "cancelled" || snap.State.PlanTier.Equals("free", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { error = "There is no active paid subscription to change." });
        await store.SetCancelAtPeriodEndAsync(tenantId, cancel); // end-of-period semantics: access continues until the period ends (AC-B-3)
        await auditService.LogAsync(new AuditEntry(cancel ? "billing.cancel_scheduled" : "billing.cancel_revoked", "Subscription", tenantId));
        return NoContent();
    }

    /// <summary>Signed, idempotent provider webhook. Unsigned or badly signed requests change nothing.</summary>
    [HttpPost("/api/webhooks/billing")] // /api/webhooks is exempt from tenant-header resolution; the tenant comes from the signed payload
    [AllowAnonymous]
    public async Task<IActionResult> Webhook()
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();
        if (string.IsNullOrEmpty(WebhookSecret)) return StatusCode(501, new { error = "Webhooks are not configured." });
        if (!BillingRules.VerifySignature(WebhookSecret, body, Request.Headers["X-Billing-Signature"].ToString())) return Unauthorized();

        WebhookPayload? p;
        try { p = JsonSerializer.Deserialize<WebhookPayload>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return BadRequest(); }
        if (p is null || string.IsNullOrWhiteSpace(p.EventId) || p.TenantId == Guid.Empty) return BadRequest();

        var outcome = await store.ApplyEventAsync(p.TenantId, new BillingEvent(p.EventId, p.Type, p.PlanTier, p.OccurredAt.ToUniversalTime(), p.PeriodEnd?.ToUniversalTime()), p.AmountPhp);
        if (outcome is EventOutcome.Applied)
            await auditService.LogAsync(new AuditEntry($"billing.{p.Type}", "Subscription", p.TenantId, AfterSnapshot: new { p.PlanTier }));
        return Ok(new { outcome = outcome?.ToString().ToLowerInvariant() ?? "duplicate" });
    }
}

public record PlanCheckoutRequest(string PlanTier);
