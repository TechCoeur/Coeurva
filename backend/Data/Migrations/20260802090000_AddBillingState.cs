using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>CRVA-100: subscription lifecycle columns and an idempotency ledger for billing webhooks. Dapper-only access (no model-snapshot change).</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260802090000_AddBillingState")]
    public partial class AddBillingState : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS cancel_at_period_end boolean NOT NULL DEFAULT false;
                ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS current_period_end timestamptz NULL;
                ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS past_due_since timestamptz NULL;
                ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS last_event_at timestamptz NULL;

                CREATE TABLE IF NOT EXISTS public.billing_events (
                    id                uuid PRIMARY KEY,
                    tenant_id         uuid NOT NULL,
                    provider_event_id text NOT NULL,
                    event_type        text NOT NULL,
                    occurred_at       timestamptz NOT NULL,
                    outcome           text NOT NULL,
                    plan_tier         text NULL,
                    amount_php        numeric(18,2) NULL,
                    created_at        timestamptz NOT NULL DEFAULT now()
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_billing_events_provider_event ON public.billing_events (provider_event_id);
                CREATE INDEX IF NOT EXISTS ix_billing_events_tenant ON public.billing_events (tenant_id, occurred_at DESC);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS public.billing_events;
                ALTER TABLE public.tenant_subscriptions DROP COLUMN IF EXISTS last_event_at;
                ALTER TABLE public.tenant_subscriptions DROP COLUMN IF EXISTS past_due_since;
                ALTER TABLE public.tenant_subscriptions DROP COLUMN IF EXISTS current_period_end;
                ALTER TABLE public.tenant_subscriptions DROP COLUMN IF EXISTS cancel_at_period_end;
                """);
        }
    }
}
