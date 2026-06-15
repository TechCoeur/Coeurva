using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDoubleEntryBookkeeping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- ── journal_entries new columns ────────────────────────────────────────
                ALTER TABLE journal_entries
                    ADD COLUMN IF NOT EXISTS description        TEXT,
                    ADD COLUMN IF NOT EXISTS reference_type     TEXT
                        CHECK (reference_type IN ('invoice','payment','manual','adjustment')),
                    ADD COLUMN IF NOT EXISTS reference_id       UUID,
                    ADD COLUMN IF NOT EXISTS is_posted          BOOLEAN NOT NULL DEFAULT false,
                    ADD COLUMN IF NOT EXISTS created_by         UUID;

                -- ── journal_entry_lines new columns ────────────────────────────────────
                ALTER TABLE journal_entry_lines
                    ADD COLUMN IF NOT EXISTS account_id     UUID REFERENCES chart_of_accounts(id),
                    ADD COLUMN IF NOT EXISTS debit_amount   BIGINT NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS credit_amount  BIGINT NOT NULL DEFAULT 0;

                -- ── debit/credit exclusivity check ─────────────────────────────────────
                ALTER TABLE journal_entry_lines
                    DROP CONSTRAINT IF EXISTS chk_debit_credit_exclusive;

                ALTER TABLE journal_entry_lines
                    ADD CONSTRAINT chk_debit_credit_exclusive
                    CHECK (
                        debit_amount  >= 0
                        AND credit_amount >= 0
                        AND (debit_amount = 0 OR credit_amount = 0)
                    );

                -- ── balance trigger ─────────────────────────────────────────────────────
                CREATE OR REPLACE FUNCTION validate_journal_balance()
                RETURNS TRIGGER
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    v_total_debit  BIGINT;
                    v_total_credit BIGINT;
                BEGIN
                    SELECT
                        COALESCE(SUM(debit_amount),  0),
                        COALESCE(SUM(credit_amount), 0)
                    INTO v_total_debit, v_total_credit
                    FROM journal_entry_lines
                    WHERE journal_entry_id = NEW.journal_entry_id
                      AND (debit_amount > 0 OR credit_amount > 0);

                    IF v_total_debit <> v_total_credit THEN
                        RAISE EXCEPTION
                            'Journal entry % is unbalanced: total debits = %, total credits = %',
                            NEW.journal_entry_id,
                            v_total_debit,
                            v_total_credit;
                    END IF;

                    RETURN NEW;
                END;
                $$;

                -- Fire AFTER INSERT on each row so every new line re-checks the running totals.
                -- The C# service inserts the header first, then all lines in a transaction;
                -- the trigger therefore only fires during commits where lines are actually present.
                DROP TRIGGER IF EXISTS trg_validate_journal_balance ON journal_entry_lines;

                CREATE CONSTRAINT TRIGGER trg_validate_journal_balance
                    AFTER INSERT ON journal_entry_lines
                    DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW
                    EXECUTE FUNCTION validate_journal_balance();

                -- ── indexes ─────────────────────────────────────────────────────────────
                CREATE INDEX IF NOT EXISTS idx_jel_account_id
                    ON journal_entry_lines (account_id);

                CREATE INDEX IF NOT EXISTS idx_je_tenant_posted
                    ON journal_entries (tenant_id, is_posted, entry_date)
                    WHERE is_deleted = false;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_validate_journal_balance ON journal_entry_lines;
                DROP FUNCTION IF EXISTS validate_journal_balance();

                DROP INDEX IF EXISTS idx_jel_account_id;
                DROP INDEX IF EXISTS idx_je_tenant_posted;

                ALTER TABLE journal_entry_lines
                    DROP CONSTRAINT IF EXISTS chk_debit_credit_exclusive,
                    DROP COLUMN IF EXISTS account_id,
                    DROP COLUMN IF EXISTS debit_amount,
                    DROP COLUMN IF EXISTS credit_amount;

                ALTER TABLE journal_entries
                    DROP COLUMN IF EXISTS description,
                    DROP COLUMN IF EXISTS reference_type,
                    DROP COLUMN IF EXISTS reference_id,
                    DROP COLUMN IF EXISTS is_posted,
                    DROP COLUMN IF EXISTS created_by;
                """);
        }
    }
}
