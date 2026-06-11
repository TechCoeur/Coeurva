using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations;

public partial class ReshapeAuditLog : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Add sub_account_id
        migrationBuilder.AddColumn<Guid>(
            name: "sub_account_id",
            table: "audit_logs",
            type: "uuid",
            nullable: true);

        // Rename entity_name → entity_type
        migrationBuilder.RenameColumn(
            name: "entity_name",
            table: "audit_logs",
            newName: "entity_type");

        // Rename old_values → before_snapshot
        migrationBuilder.RenameColumn(
            name: "old_values",
            table: "audit_logs",
            newName: "before_snapshot");

        // Rename new_values → after_snapshot
        migrationBuilder.RenameColumn(
            name: "new_values",
            table: "audit_logs",
            newName: "after_snapshot");

        // Change entity_id from text to uuid (cast existing values, dropping rows that don't parse)
        migrationBuilder.Sql("""
            ALTER TABLE audit_logs
            ALTER COLUMN entity_id TYPE uuid
            USING CASE
                WHEN entity_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
                THEN entity_id::uuid
                ELSE NULL
            END;
            """);

        // Drop old composite index (name changes invalidate it)
        migrationBuilder.DropIndex(
            name: "ix_audit_logs_entity_name_entity_id",
            table: "audit_logs");

        // Recreate index with new column name
        migrationBuilder.CreateIndex(
            name: "ix_audit_logs_entity_type_entity_id",
            table: "audit_logs",
            columns: ["entity_type", "entity_id"]);

        // Widen action column to 100 chars
        migrationBuilder.AlterColumn<string>(
            name: "action",
            table: "audit_logs",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(50)",
            oldMaxLength: 50);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_audit_logs_entity_type_entity_id",
            table: "audit_logs");

        migrationBuilder.DropColumn(
            name: "sub_account_id",
            table: "audit_logs");

        migrationBuilder.RenameColumn(
            name: "entity_type",
            table: "audit_logs",
            newName: "entity_name");

        migrationBuilder.RenameColumn(
            name: "before_snapshot",
            table: "audit_logs",
            newName: "old_values");

        migrationBuilder.RenameColumn(
            name: "after_snapshot",
            table: "audit_logs",
            newName: "new_values");

        migrationBuilder.Sql("""
            ALTER TABLE audit_logs
            ALTER COLUMN entity_id TYPE text USING entity_id::text;
            """);

        migrationBuilder.CreateIndex(
            name: "ix_audit_logs_entity_name_entity_id",
            table: "audit_logs",
            columns: ["entity_name", "entity_id"]);

        migrationBuilder.AlterColumn<string>(
            name: "action",
            table: "audit_logs",
            type: "character varying(50)",
            maxLength: 50,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(100)",
            oldMaxLength: 100);
    }
}
