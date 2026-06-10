using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSoftDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Column was applied directly via SQL migration 003_soft_delete_base.sql.
            // Use IF NOT EXISTS so the migration is idempotent whether run before or after that script.
            migrationBuilder.Sql("""
                ALTER TABLE branches
                ADD COLUMN IF NOT EXISTS is_deleted boolean NOT NULL DEFAULT false;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_deleted",
                table: "branches");
        }
    }
}
