using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MapJournalEntryLineDoubleEntryColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Columns were added via raw SQL in 20260615000001_AddDoubleEntryBookkeeping.
            // This migration syncs the EF Core model snapshot; no DDL needed.
            migrationBuilder.Sql("""
                ALTER TABLE journal_entry_lines
                    ADD COLUMN IF NOT EXISTS account_id    UUID,
                    ADD COLUMN IF NOT EXISTS debit_amount  BIGINT NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS credit_amount BIGINT NOT NULL DEFAULT 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally a no-op: removing these columns would destroy ledger data.
        }
    }
}
