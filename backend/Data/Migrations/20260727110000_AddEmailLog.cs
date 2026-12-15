using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-91: most recent outbound send per (tenant, type, entity, recipient), used to drop accidental duplicate
    /// emails (invoice delivery, team invites) inside a short window. Purged by DatabaseCleanupJob after 7 days.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260727110000_AddEmailLog")]
    public partial class AddEmailLog : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.email_log (
                    tenant_id  UUID        NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                    type       TEXT        NOT NULL,
                    entity_id  TEXT        NOT NULL,
                    recipient  TEXT        NOT NULL,
                    sent_at    TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    PRIMARY KEY (tenant_id, type, entity_id, recipient)
                );
                CREATE INDEX IF NOT EXISTS ix_email_log_sent_at ON public.email_log (sent_at);

                -- Only ever touched by the API's own connection; invisible to browser (anon/authenticated) clients.
                ALTER TABLE public.email_log ENABLE ROW LEVEL SECURITY;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS public.email_log;");
        }
    }
}
