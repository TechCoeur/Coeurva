using System.Security.Cryptography;
using System.Text;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Services.Billing;
using Microsoft.AspNetCore.Authorization;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-100 — provider-independent billing rules (feature gate, lifecycle, webhook ordering/signature, proration, role matrix).</summary>
public class BillingBddTests
{
    private static readonly DateTime Now = new(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc);
    private static SubscriptionState Sub(string tier = "pro", string status = "active", DateTime? end = null, bool cancel = false, DateTime? pastDue = null, DateTime? last = null) =>
        new(tier, status, end, cancel, pastDue, last);

    // TC-B-5 feature gate matrix / override
    [Theory]
    [InlineData("free", false)] [InlineData("starter", false)] [InlineData("pro", true)] [InlineData("Business", true)] [InlineData("enterprise", true)] [InlineData("bogus", false)]
    public void Ai_feature_requires_pro_or_above(string tier, bool expected) =>
        Assert.Equal(expected, BillingRules.TierIncludes(BillingRules.SubscriptionTier(Sub(tier), Now), "ai_analysis"));

    [Fact]
    public void Unexpired_admin_override_wins_over_the_subscription()
    {
        Assert.Equal("business", BillingRules.EffectiveTier(Sub("free"), "business", Now.AddDays(5), Now));
        Assert.Equal("business", BillingRules.EffectiveTier(Sub("free"), "business", null, Now));
        Assert.Equal("free", BillingRules.EffectiveTier(Sub("free"), "business", Now.AddDays(-1), Now));
        Assert.Equal("pro", BillingRules.EffectiveTier(Sub("pro", "past_due", pastDue: Now.AddDays(-30)), "pro", null, Now)); // override beats gating
        Assert.Equal("pro", BillingRules.EffectiveTier(Sub("pro"), "nonsense", null, Now)); // unknown override ignored
    }

    // TC-B-3 cancel at period end
    [Fact]
    public void Cancel_keeps_access_until_period_end_then_downgrades()
    {
        var end = Now.AddDays(10);
        var s = Sub("pro", end: end, cancel: true);
        Assert.Equal("pro", BillingRules.SubscriptionTier(s, Now));
        Assert.Equal("pro", BillingRules.SubscriptionTier(s, end.AddSeconds(-1)));
        Assert.Equal("free", BillingRules.SubscriptionTier(s, end));
        Assert.Equal("pro", BillingRules.SubscriptionTier(s with { CancelAtPeriodEnd = false }, end.AddDays(1)));
    }

    // TC-B-4 failed payment -> grace -> gated
    [Fact]
    public void Past_due_keeps_access_during_grace_then_gates_without_deleting_anything()
    {
        var since = Now.AddDays(-3);
        var s = Sub("pro", "past_due", pastDue: since);
        Assert.Equal("pro", BillingRules.SubscriptionTier(s, Now));
        Assert.Equal(since.AddDays(7), BillingRules.GraceEndsAt(s));
        Assert.Equal("free", BillingRules.SubscriptionTier(s, since.AddDays(7)));
        Assert.Equal("free", BillingRules.SubscriptionTier(Sub("pro", "cancelled"), Now));
    }

    // TC-B-2 activation and ordering
    [Fact]
    public void Payment_success_activates_plan_and_clears_past_due_and_pending_cancel()
    {
        var s = Sub("free", "past_due", pastDue: Now.AddDays(-2), cancel: true);
        var (next, outcome) = BillingRules.Apply(s, new BillingEvent("e1", "payment_succeeded", "pro", Now, Now.AddDays(30)));
        Assert.Equal(EventOutcome.Applied, outcome);
        Assert.Equal(("pro", "active", false), (next.PlanTier, next.Status, next.CancelAtPeriodEnd));
        Assert.Null(next.PastDueSince);
        Assert.Equal(Now.AddDays(30), next.CurrentPeriodEnd);
    }

    [Fact]
    public void Out_of_order_and_unknown_events_do_not_change_state()
    {
        var s = Sub("pro", last: Now);
        Assert.Equal(EventOutcome.Stale, BillingRules.Apply(s, new BillingEvent("e", "payment_failed", null, Now.AddMinutes(-1), null)).Outcome);
        Assert.Equal(EventOutcome.Ignored, BillingRules.Apply(s, new BillingEvent("e", "something_else", null, Now.AddMinutes(1), null)).Outcome);
        Assert.Equal(EventOutcome.Ignored, BillingRules.Apply(s, new BillingEvent("e", "payment_succeeded", "platinum", Now.AddMinutes(1), null)).Outcome);
    }

    [Fact]
    public void Repeated_failures_keep_the_original_past_due_start()
    {
        var (a, _) = BillingRules.Apply(Sub("pro"), new BillingEvent("e1", "payment_failed", null, Now, null));
        var (b, _) = BillingRules.Apply(a, new BillingEvent("e2", "payment_failed", null, Now.AddDays(2), null));
        Assert.Equal(Now, b.PastDueSince);
        Assert.Equal("past_due", b.Status);
    }

    // webhook signature
    [Fact]
    public void Signature_must_be_a_valid_hmac_of_the_body()
    {
        const string secret = "whsec_test", body = "{\"eventId\":\"1\"}";
        var good = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));
        Assert.True(BillingRules.VerifySignature(secret, body, good));
        Assert.True(BillingRules.VerifySignature(secret, body, good.ToLowerInvariant()));
        Assert.False(BillingRules.VerifySignature(secret, body + " ", good));
        Assert.False(BillingRules.VerifySignature("other", body, good));
        Assert.False(BillingRules.VerifySignature(secret, body, null));
        Assert.False(BillingRules.VerifySignature(secret, body, "not-hex"));
        Assert.False(BillingRules.VerifySignature("", body, good));
    }

    [Theory]
    [InlineData(1000, 2000, 15, 30, 500.00)]
    [InlineData(2000, 1000, 15, 30, -500.00)]
    [InlineData(1000, 1000, 10, 30, 0)]
    [InlineData(1000, 2000, 99, 30, 1000.00)]
    [InlineData(1000, 2000, 10, 0, 0)]
    public void Proration_preview(double cur, double next, int remaining, int period, double expected) =>
        Assert.Equal((decimal)expected, BillingRules.ProrationPhp((decimal)cur, (decimal)next, remaining, period));

    // TC-B-6 role matrix + audit
    private static string? Policy(string method) =>
        typeof(BillingController).GetMethod(method)!.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().FirstOrDefault()?.Policy;

    [Fact]
    public void Only_owners_change_the_plan_and_the_webhook_is_the_only_anonymous_endpoint()
    {
        foreach (var m in new[] { nameof(BillingController.Checkout), nameof(BillingController.Cancel), nameof(BillingController.Reactivate) })
            Assert.Equal(Policies.OwnerOnly, Policy(m));
        Assert.Equal(Policies.ViewerOrAbove, Policy(nameof(BillingController.GetSubscription)));
        Assert.Equal(Policies.AccountantOrAbove, Policy(nameof(BillingController.History)));
        Assert.Contains(typeof(BillingController).GetMethod(nameof(BillingController.Webhook))!.GetCustomAttributes(true), a => a is AllowAnonymousAttribute);
    }

    [Fact]
    public void Plans_catalogue_has_no_invented_prices()
    {
        Assert.All(BillingRules.Plans.Where(p => p.Tier != "free"), p => Assert.Null(p.PriceMonthlyPhp)); // OQ-B2 undecided
        Assert.Contains(BillingRules.Plans, p => p.Tier == "pro" && p.Features.Contains("AI Analysis"));
    }
}
