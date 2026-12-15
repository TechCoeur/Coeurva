using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-90: at most one auto-generated journal entry per invoice/payment.
    /// Existing duplicates (a retried post that double-counted the ledger) are soft-deleted, keeping the earliest entry,
    /// then a partial unique index prevents new ones. Manual / adjustment entries are out of scope for the index.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260727090000_AddAutoJournalUniqueReference")]
    public partial class AddAutoJournalUniqueReference : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT id,
                           ROW_NUMBER() OVER (
                               PARTITION BY tenant_id, reference_type, reference_id
                               ORDER BY created_at, id) AS rn
                    FROM public.journal_entries
                    WHERE is_auto_generated = true
                      AND is_deleted = false
                      AND reference_id IS NOT NULL
                      AND reference_type IN ('invoice', 'payment')
                )
                UPDATE public.journal_entries je
                   SET is_deleted = true, deleted_at = NOW(), updated_at = NOW()
                  FROM ranked r
                 WHERE je.id = r.id AND r.rn > 1;

                CREATE UNIQUE INDEX IF NOT EXISTS ux_journal_entries_auto_reference
                    ON public.journal_entries (tenant_id, reference_type, reference_id)
                    WHERE is_auto_generated = true
                      AND is_deleted = false
                      AND reference_id IS NOT NULL
                      AND reference_type IN ('invoice', 'payment');
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Soft-deleted duplicates are intentionally not resurrected.
            migrationBuilder.Sql("DROP INDEX IF EXISTS public.ux_journal_entries_auto_reference;");
        }
    }
}
