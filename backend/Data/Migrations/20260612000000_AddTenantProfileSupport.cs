using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations;

public partial class AddTenantProfileSupport : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Suspension fields on tenants
        migrationBuilder.Sql("""
            ALTER TABLE public.tenants
                ADD COLUMN IF NOT EXISTS suspension_reason text,
                ADD COLUMN IF NOT EXISTS suspended_at timestamptz;
            """);

        // Subscription table (one-to-one with tenants)
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS public.tenant_subscriptions (
                id                        uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
                tenant_id                 uuid NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                plan_tier                 varchar(50) NOT NULL DEFAULT 'free',
                paymongo_subscription_id  text,
                status                    varchar(50) NOT NULL DEFAULT 'active',
                next_billing_date         timestamptz,
                next_billing_amount_php   numeric(12,2),
                created_at                timestamptz NOT NULL DEFAULT now(),
                updated_at                timestamptz NOT NULL DEFAULT now()
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ix_tenant_subscriptions_tenant_id
                ON public.tenant_subscriptions(tenant_id);
            """);

        // Plan history table
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS public.tenant_plan_history (
                id          uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
                tenant_id   uuid NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                plan_tier   varchar(50) NOT NULL,
                started_at  timestamptz NOT NULL DEFAULT now(),
                ended_at    timestamptz,
                created_at  timestamptz NOT NULL DEFAULT now()
            );

            CREATE INDEX IF NOT EXISTS ix_tenant_plan_history_tenant_id
                ON public.tenant_plan_history(tenant_id);
            """);

        // Billing transactions table (SaaS payments via PayMongo)
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS public.tenant_billing_transactions (
                id                    uuid PRIMARY KEY DEFAULT uuid_generate_v4(),
                tenant_id             uuid NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                paymongo_payment_id   text,
                amount_php            numeric(12,2) NOT NULL,
                status                varchar(50) NOT NULL DEFAULT 'paid',
                processed_at          timestamptz NOT NULL DEFAULT now(),
                created_at            timestamptz NOT NULL DEFAULT now()
            );

            CREATE INDEX IF NOT EXISTS ix_tenant_billing_transactions_tenant_id
                ON public.tenant_billing_transactions(tenant_id);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS public.tenant_billing_transactions;");
        migrationBuilder.Sql("DROP TABLE IF EXISTS public.tenant_plan_history;");
        migrationBuilder.Sql("DROP TABLE IF EXISTS public.tenant_subscriptions;");
        migrationBuilder.Sql("""
            ALTER TABLE public.tenants
                DROP COLUMN IF EXISTS suspension_reason,
                DROP COLUMN IF EXISTS suspended_at;
            """);
    }
}
