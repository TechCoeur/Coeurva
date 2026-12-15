using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-101: Error Log columns on app_errors (fingerprint grouping, severity, correlation id, triage state) and an append-only
    /// admin_activity_logs table. UPDATE is always blocked by trigger; DELETE only inside the retention job's transaction.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260803090000_AddAdminLogs")]
    public partial class AddAdminLogs : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS severity text NOT NULL DEFAULT 'error';
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS fingerprint text NULL;
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS correlation_id text NULL;
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triage_state text NOT NULL DEFAULT 'open';
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triage_note text NULL;
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triaged_by uuid NULL;
                ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triaged_at timestamptz NULL;
                CREATE INDEX IF NOT EXISTS ix_app_errors_occurred ON public.app_errors (occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_app_errors_fingerprint ON public.app_errors (fingerprint, occurred_at DESC);

                CREATE TABLE IF NOT EXISTS public.admin_activity_logs (
                    id           uuid PRIMARY KEY,
                    occurred_at  timestamptz NOT NULL DEFAULT now(),
                    actor_id     uuid NULL,
                    actor_email  text NULL,
                    actor_role   text NULL,
                    action       text NOT NULL,
                    target_type  text NULL,
                    target_id    text NULL,
                    tenant_id    uuid NULL,
                    ip_address   text NULL,
                    http_status  integer NULL,
                    detail       text NULL
                );
                CREATE INDEX IF NOT EXISTS ix_admin_activity_occurred ON public.admin_activity_logs (occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_admin_activity_actor ON public.admin_activity_logs (actor_id, occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_admin_activity_tenant ON public.admin_activity_logs (tenant_id, occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_admin_activity_action ON public.admin_activity_logs (action, occurred_at DESC);

                CREATE OR REPLACE FUNCTION public.admin_activity_logs_guard() RETURNS trigger AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        RAISE EXCEPTION 'admin_activity_logs is append-only';
                    END IF;
                    IF TG_OP = 'DELETE' AND COALESCE(current_setting('coeurva.retention', true), '') <> 'on' THEN
                        RAISE EXCEPTION 'admin_activity_logs rows can only be removed by the retention job';
                    END IF;
                    RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
                END;
                $$ LANGUAGE plpgsql;

                DROP TRIGGER IF EXISTS trg_admin_activity_logs_guard ON public.admin_activity_logs;
                CREATE TRIGGER trg_admin_activity_logs_guard BEFORE UPDATE OR DELETE ON public.admin_activity_logs
                    FOR EACH ROW EXECUTE FUNCTION public.admin_activity_logs_guard();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_admin_activity_logs_guard ON public.admin_activity_logs;
                DROP FUNCTION IF EXISTS public.admin_activity_logs_guard();
                DROP TABLE IF EXISTS public.admin_activity_logs;
                DROP INDEX IF EXISTS public.ix_app_errors_fingerprint;
                DROP INDEX IF EXISTS public.ix_app_errors_occurred;
                ALTER TABLE public.app_errors DROP COLUMN IF EXISTS triaged_at, DROP COLUMN IF EXISTS triaged_by, DROP COLUMN IF EXISTS triage_note,
                    DROP COLUMN IF EXISTS triage_state, DROP COLUMN IF EXISTS correlation_id, DROP COLUMN IF EXISTS fingerprint, DROP COLUMN IF EXISTS severity;
                """);
        }
    }
}
