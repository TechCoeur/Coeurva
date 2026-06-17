using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    public partial class AddCoaManagementColumns : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE chart_of_accounts
                    ADD COLUMN IF NOT EXISTS parent_id     UUID REFERENCES chart_of_accounts(id) ON DELETE SET NULL,
                    ADD COLUMN IF NOT EXISTS is_system     BOOLEAN NOT NULL DEFAULT false,
                    ADD COLUMN IF NOT EXISTS is_active     BOOLEAN NOT NULL DEFAULT true,
                    ADD COLUMN IF NOT EXISTS tax_treatment TEXT NOT NULL DEFAULT 'none'
                        CHECK (tax_treatment IN ('vat_output','vat_input','ewt','exempt','none'));

                CREATE INDEX IF NOT EXISTS IX_chart_of_accounts_tenant_type
                    ON chart_of_accounts (tenant_id, account_type)
                    WHERE is_deleted = false;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS IX_chart_of_accounts_tenant_type;

                ALTER TABLE chart_of_accounts
                    DROP COLUMN IF EXISTS parent_id,
                    DROP COLUMN IF EXISTS is_system,
                    DROP COLUMN IF EXISTS is_active,
                    DROP COLUMN IF EXISTS tax_treatment;
                """);
        }
    }
}
