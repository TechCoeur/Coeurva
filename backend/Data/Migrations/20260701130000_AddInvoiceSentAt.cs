using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    public partial class AddInvoiceSentAt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS sent_at TIMESTAMPTZ NULL;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices
                    DROP COLUMN IF EXISTS sent_at;
                """);
        }
    }
}
