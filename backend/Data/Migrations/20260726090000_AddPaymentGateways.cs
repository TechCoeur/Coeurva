using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// Gateway-agnostic payments: each business connects its own gateway account(s).
    /// payments gets provider + provider_payment_id (unique per provider); payment_attempts links an
    /// invoice to the hosted checkout we created; tenant_payment_gateways holds encrypted credentials.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260726090000_AddPaymentGateways")]
    public partial class AddPaymentGateways : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.payments
                    ADD COLUMN IF NOT EXISTS provider            TEXT NULL,
                    ADD COLUMN IF NOT EXISTS provider_payment_id TEXT NULL;

                UPDATE public.payments
                   SET provider = 'paymongo', provider_payment_id = paymongo_payment_id
                 WHERE paymongo_payment_id IS NOT NULL AND provider IS NULL;

                CREATE UNIQUE INDEX IF NOT EXISTS ux_payments_provider_payment_id
                    ON public.payments (provider, provider_payment_id)
                    WHERE provider_payment_id IS NOT NULL;

                CREATE TABLE IF NOT EXISTS public.tenant_payment_gateways (
                    id                    UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    tenant_id             UUID NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                    provider              TEXT NOT NULL,
                    credentials_encrypted TEXT NOT NULL DEFAULT '',
                    is_enabled            BOOLEAN NOT NULL DEFAULT false,
                    created_at            TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at            TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    UNIQUE (tenant_id, provider)
                );

                CREATE TABLE IF NOT EXISTS public.payment_attempts (
                    id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    tenant_id           UUID NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                    invoice_id          UUID NOT NULL REFERENCES public.invoices(id),
                    provider            TEXT NOT NULL,
                    provider_payment_id TEXT NOT NULL,
                    status              TEXT NOT NULL DEFAULT 'pending',
                    created_at          TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at          TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    UNIQUE (provider, provider_payment_id)
                );
                CREATE INDEX IF NOT EXISTS ix_payment_attempts_invoice ON public.payment_attempts (invoice_id, created_at DESC);

                -- Secrets and attempts are only ever touched by the API's own connection.
                -- RLS on with no policies = invisible to browser (Supabase anon/authenticated) clients.
                ALTER TABLE public.tenant_payment_gateways ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.payment_attempts        ENABLE ROW LEVEL SECURITY;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS public.payment_attempts;
                DROP TABLE IF EXISTS public.tenant_payment_gateways;
                DROP INDEX IF EXISTS public.ux_payments_provider_payment_id;
                ALTER TABLE public.payments
                    DROP COLUMN IF EXISTS provider_payment_id,
                    DROP COLUMN IF EXISTS provider;
                """);
        }
    }
}
