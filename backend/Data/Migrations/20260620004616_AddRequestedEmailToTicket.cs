using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRequestedEmailToTicket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Column may already exist if SQL migration 013 was applied manually
            migrationBuilder.Sql("""
                ALTER TABLE public.onboarding_tickets
                ADD COLUMN IF NOT EXISTS requested_email TEXT;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "requested_email",
                table: "onboarding_tickets");
        }
    }
}
