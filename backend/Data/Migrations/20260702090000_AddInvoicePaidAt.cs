using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260702090000_AddInvoicePaidAt")]
    public partial class AddInvoicePaidAt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS paid_at TIMESTAMPTZ NULL;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    DROP COLUMN IF EXISTS paid_at;
                """);
        }
    }
}
