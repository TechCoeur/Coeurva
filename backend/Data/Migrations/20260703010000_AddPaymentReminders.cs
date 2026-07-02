using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260703010000_AddPaymentReminders")]
    public partial class AddPaymentReminders : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.reminder_rules (
                    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    tenant_id UUID NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                    days_offset INT NOT NULL,
                    is_enabled BOOLEAN NOT NULL DEFAULT true,
                    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
                );
                """);

            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_reminder_rules_tenant_id
                    ON public.reminder_rules (tenant_id);
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.reminder_log (
                    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    invoice_id UUID NOT NULL REFERENCES public.invoices(id) ON DELETE CASCADE,
                    rule_id UUID NOT NULL REFERENCES public.reminder_rules(id) ON DELETE CASCADE,
                    sent_at TIMESTAMPTZ NOT NULL DEFAULT now()
                );
                """);

            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX IF NOT EXISTS ux_reminder_log_invoice_rule
                    ON public.reminder_log (invoice_id, rule_id);
                """);

            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS reminders_disabled BOOLEAN NOT NULL DEFAULT false;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS public.reminder_log;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS public.reminder_rules;");
            migrationBuilder.Sql("ALTER TABLE public.invoices DROP COLUMN IF EXISTS reminders_disabled;");
        }
    }
}
