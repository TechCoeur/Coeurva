using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sub_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sub_accounts", x => x.id);
                    table.ForeignKey(
                        name: "FK_sub_accounts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sub_accounts_tenant_id",
                table: "sub_accounts",
                column: "tenant_id");

            // Add sub_account_id FK to financial tables (Dapper-managed, added via raw SQL)
            migrationBuilder.Sql("ALTER TABLE invoices ADD COLUMN IF NOT EXISTS sub_account_id uuid REFERENCES sub_accounts(id) ON DELETE SET NULL;");
            migrationBuilder.Sql("ALTER TABLE journal_entries ADD COLUMN IF NOT EXISTS sub_account_id uuid REFERENCES sub_accounts(id) ON DELETE SET NULL;");
            migrationBuilder.Sql("ALTER TABLE payments ADD COLUMN IF NOT EXISTS sub_account_id uuid REFERENCES sub_accounts(id) ON DELETE SET NULL;");
            migrationBuilder.Sql("ALTER TABLE chart_of_accounts ADD COLUMN IF NOT EXISTS sub_account_id uuid REFERENCES sub_accounts(id) ON DELETE SET NULL;");
            migrationBuilder.Sql("ALTER TABLE expense_records ADD COLUMN IF NOT EXISTS sub_account_id uuid REFERENCES sub_accounts(id) ON DELETE SET NULL;");

            // Contact is EF Core managed
            migrationBuilder.AddColumn<Guid>(
                name: "sub_account_id",
                table: "contacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_contacts_sub_account_id",
                table: "contacts",
                column: "sub_account_id");

            migrationBuilder.AddForeignKey(
                name: "FK_contacts_sub_accounts_sub_account_id",
                table: "contacts",
                column: "sub_account_id",
                principalTable: "sub_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // RLS policy helpers — enable RLS on sub_accounts (Supabase enforces at DB level)
            migrationBuilder.Sql("""
                ALTER TABLE sub_accounts ENABLE ROW LEVEL SECURITY;

                CREATE POLICY sub_accounts_tenant_isolation ON sub_accounts
                    USING (tenant_id = current_setting('app.current_tenant_id', true)::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_contacts_sub_accounts_sub_account_id", table: "contacts");
            migrationBuilder.DropIndex(name: "IX_contacts_sub_account_id", table: "contacts");
            migrationBuilder.DropColumn(name: "sub_account_id", table: "contacts");

            migrationBuilder.Sql("ALTER TABLE invoices DROP COLUMN IF EXISTS sub_account_id;");
            migrationBuilder.Sql("ALTER TABLE journal_entries DROP COLUMN IF EXISTS sub_account_id;");
            migrationBuilder.Sql("ALTER TABLE payments DROP COLUMN IF EXISTS sub_account_id;");
            migrationBuilder.Sql("ALTER TABLE chart_of_accounts DROP COLUMN IF EXISTS sub_account_id;");
            migrationBuilder.Sql("ALTER TABLE expense_records DROP COLUMN IF EXISTS sub_account_id;");

            migrationBuilder.DropTable(name: "sub_accounts");
        }
    }
}
