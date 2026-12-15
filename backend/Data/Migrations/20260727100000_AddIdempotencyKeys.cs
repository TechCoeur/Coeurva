using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-87: Idempotency-Key records for money-creating POST endpoints.
    /// Unique per (tenant, key, endpoint); response_status is NULL while the first request is in flight.
    /// Rows are purged by DatabaseCleanupJob after 48h.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260727100000_AddIdempotencyKeys")]
    public partial class AddIdempotencyKeys : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.idempotency_keys (
                    tenant_id       UUID        NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
                    "key"           TEXT        NOT NULL,
                    endpoint        TEXT        NOT NULL,
                    request_hash    TEXT        NOT NULL,
                    response_status INT         NULL,
                    response_body   TEXT        NULL,
                    created_at      TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    PRIMARY KEY (tenant_id, "key", endpoint)
                );
                CREATE INDEX IF NOT EXISTS ix_idempotency_keys_created_at ON public.idempotency_keys (created_at);

                -- Only ever touched by the API's own connection; invisible to browser (anon/authenticated) clients.
                ALTER TABLE public.idempotency_keys ENABLE ROW LEVEL SECURITY;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS public.idempotency_keys;");
        }
    }
}
