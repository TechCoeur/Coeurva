using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260724090000_AddInvoiceFxColumns")]
    public partial class AddInvoiceFxColumns : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS fx_rate_used DECIMAL(15,6) NULL,
                    ADD COLUMN IF NOT EXISTS fx_rate_source TEXT NULL,
                    ADD COLUMN IF NOT EXISTS php_equivalent_total BIGINT NULL;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    DROP COLUMN IF EXISTS fx_rate_used,
                    DROP COLUMN IF EXISTS fx_rate_source,
                    DROP COLUMN IF EXISTS php_equivalent_total;
                """);
        }
    }
}
