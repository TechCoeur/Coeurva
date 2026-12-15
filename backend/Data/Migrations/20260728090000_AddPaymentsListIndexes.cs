using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-94: supports the paged/filtered Payments page (tenant + period scans, per-invoice lookups). Index-only; no model change.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260728090000_AddPaymentsListIndexes")]
    public partial class AddPaymentsListIndexes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_payments_tenant_paid_at
                    ON public.payments (tenant_id, paid_at DESC) WHERE is_deleted = false;
                CREATE INDEX IF NOT EXISTS ix_payments_invoice_id
                    ON public.payments (invoice_id) WHERE is_deleted = false;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS public.ix_payments_tenant_paid_at;
                DROP INDEX IF EXISTS public.ix_payments_invoice_id;
                """);
        }
    }
}
