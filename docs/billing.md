# Tenant plan billing (CRVA-100)

## Status: provider integration NOT built
The ticket requires OQ-B1 (provider) and OQ-B2 (plans/prices) to be decided before provider code. They are not, so this delivers everything provider-independent and stops at the provider boundary.

## Built
- `BillingRules` (pure): plan catalogue + feature matrix (`ai_analysis` = Pro+), effective tier (unexpired admin override wins), cancel-at-period-end, past-due grace (7 days, OQ-B3 default) then gating, event state machine (activation, failure, cancellation; stale/unknown events ignored), HMAC signature check, proration preview maths.
- Gating is computed at read time from state, so lapsed/past-due tenants lose paid features with no job and **no data is touched**. `AiStateStore` (CRVA-98 `IFeatureGate`) now uses the same rules.
- `GET /api/billing/subscription` (all roles), `GET /api/billing/history` (Accountant+), `POST cancel|reactivate|checkout` (Owner only), `POST /api/webhooks/billing` (HMAC-signed with `BILLING_WEBHOOK_SECRET`, idempotent via the unique `billing_events.provider_event_id`).
- `/settings/billing` page: plan, status, renewal, override badge, past-due/cancel banners, plan cards, owner-only cancel/keep.
- Audit entries for cancel scheduled/revoked and each applied webhook event.

## Not built (needs decisions)
- Hosted checkout session + real provider payload mapping (`checkout` returns 501 `provider_not_configured`).
- Prices (shown as "Pricing coming soon"), trial rules, monthly vs annual, proration at the provider.
- Receipts/invoices download, renewal/failed-payment emails, usage-vs-limits display (no plan limits defined), Support Portal audit view.

## Decisions taken (defaults, need sign-off)
OQ-B1 none (neutral webhook contract) · OQ-B2 tiers free/starter/pro/business/enterprise, no prices · OQ-B3 7-day grace, then Free-tier access, data retained · OQ-B4 currency PHP, cadence undecided.
Config: `BILLING_PROVIDER` (enables checkout UI), `BILLING_WEBHOOK_SECRET`.
