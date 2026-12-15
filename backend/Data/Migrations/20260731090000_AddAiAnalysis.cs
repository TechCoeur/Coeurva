using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-98: per-tenant AI settings (consent + admin kill switch), usage log (no question/answer text, no financial payloads) and feedback.
    /// Accessed via Dapper only, so no model-snapshot change.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260731090000_AddAiAnalysis")]
    public partial class AddAiAnalysis : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.tenant_ai_settings (
                    tenant_id        uuid PRIMARY KEY,
                    consent_at       timestamptz NULL,
                    consent_by       uuid NULL,
                    admin_disabled   boolean NOT NULL DEFAULT false,
                    admin_disabled_reason text NULL,
                    updated_at       timestamptz NOT NULL DEFAULT now()
                );
                CREATE TABLE IF NOT EXISTS public.ai_usage_log (
                    id              uuid PRIMARY KEY,
                    tenant_id       uuid NOT NULL,
                    user_id         uuid NULL,
                    model           text NOT NULL,
                    tools           text NOT NULL DEFAULT '',
                    input_tokens    bigint NOT NULL DEFAULT 0,
                    output_tokens   bigint NOT NULL DEFAULT 0,
                    latency_ms      integer NOT NULL DEFAULT 0,
                    cost_usd        numeric(12,6) NOT NULL DEFAULT 0,
                    outcome         text NOT NULL,
                    created_at      timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_ai_usage_tenant_created ON public.ai_usage_log (tenant_id, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_ai_usage_user_created ON public.ai_usage_log (user_id, created_at DESC);
                CREATE TABLE IF NOT EXISTS public.ai_feedback (
                    id          uuid PRIMARY KEY,
                    tenant_id   uuid NOT NULL,
                    user_id     uuid NULL,
                    usage_id    uuid NOT NULL,
                    rating      smallint NOT NULL CHECK (rating IN (-1, 1)),
                    comment     text NULL,
                    created_at  timestamptz NOT NULL DEFAULT now()
                );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS public.ai_feedback;
                DROP TABLE IF EXISTS public.ai_usage_log;
                DROP TABLE IF EXISTS public.tenant_ai_settings;
                """);
        }
    }
}
