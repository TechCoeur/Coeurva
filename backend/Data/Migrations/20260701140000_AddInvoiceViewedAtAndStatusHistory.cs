using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260701140000_AddInvoiceViewedAtAndStatusHistory")]
    public partial class AddInvoiceViewedAtAndStatusHistory : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS viewed_at TIMESTAMPTZ NULL;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.invoice_status_history (
                    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    invoice_id UUID NOT NULL REFERENCES public.invoices(id) ON DELETE CASCADE,
                    old_status TEXT NOT NULL,
                    new_status TEXT NOT NULL,
                    changed_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                    changed_by UUID NULL
                );
                """);

            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_invoice_status_history_invoice_id
                    ON public.invoice_status_history (invoice_id);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS public.invoice_status_history;
                """);

            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    DROP COLUMN IF EXISTS viewed_at;
                """);
        }
    }
}
