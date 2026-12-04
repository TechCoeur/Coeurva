using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-79 / CRVA-80: payment provenance (online vs offline), method, notes,
    /// the PayMongo payment id (idempotency key) and a running amount_paid on invoices.
    /// Amounts stay NUMERIC (major units) like the rest of the schema.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260725090000_AddPaymentTypeAndAmountPaid")]
    public partial class AddPaymentTypeAndAmountPaid : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.payments
                    ADD COLUMN IF NOT EXISTS payment_type        TEXT NOT NULL DEFAULT 'offline',
                    ADD COLUMN IF NOT EXISTS method              TEXT NULL,
                    ADD COLUMN IF NOT EXISTS notes               TEXT NULL,
                    ADD COLUMN IF NOT EXISTS currency            TEXT NULL,
                    ADD COLUMN IF NOT EXISTS paymongo_payment_id TEXT NULL,
                    ADD COLUMN IF NOT EXISTS recorded_by         UUID NULL;

                CREATE UNIQUE INDEX IF NOT EXISTS ux_payments_paymongo_payment_id
                    ON public.payments (paymongo_payment_id)
                    WHERE paymongo_payment_id IS NOT NULL;

                CREATE INDEX IF NOT EXISTS ix_payments_invoice_id
                    ON public.payments (invoice_id);

                ALTER TABLE public.invoices
                    ADD COLUMN IF NOT EXISTS amount_paid NUMERIC(18,2) NOT NULL DEFAULT 0;

                UPDATE public.invoices
                   SET amount_paid = amount - outstanding_balance
                 WHERE status = 'paid' AND amount_paid = 0;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices DROP COLUMN IF EXISTS amount_paid;
                DROP INDEX IF EXISTS public.ix_payments_invoice_id;
                DROP INDEX IF EXISTS public.ux_payments_paymongo_payment_id;
                ALTER TABLE public.payments
                    DROP COLUMN IF EXISTS recorded_by,
                    DROP COLUMN IF EXISTS paymongo_payment_id,
                    DROP COLUMN IF EXISTS currency,
                    DROP COLUMN IF EXISTS notes,
                    DROP COLUMN IF EXISTS method,
                    DROP COLUMN IF EXISTS payment_type;
                """);
        }
    }
}
