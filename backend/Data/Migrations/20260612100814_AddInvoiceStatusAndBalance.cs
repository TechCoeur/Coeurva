using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceStatusAndBalance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE invoices
                    ADD COLUMN IF NOT EXISTS outstanding_balance NUMERIC(18,2) NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS status VARCHAR(20) NOT NULL DEFAULT 'draft',
                    ADD COLUMN IF NOT EXISTS currency VARCHAR(10) NOT NULL DEFAULT 'PHP',
                    ADD COLUMN IF NOT EXISTS due_date TIMESTAMP WITH TIME ZONE,
                    ADD COLUMN IF NOT EXISTS client_id UUID;

                CREATE INDEX IF NOT EXISTS idx_invoices_status ON invoices (tenant_id, status) WHERE is_deleted = false;
                CREATE INDEX IF NOT EXISTS idx_invoices_issued_date ON invoices (tenant_id, issued_date) WHERE is_deleted = false;
                CREATE INDEX IF NOT EXISTS idx_payments_paid_at ON payments (tenant_id, paid_at) WHERE is_deleted = false;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS idx_invoices_status;
                DROP INDEX IF EXISTS idx_invoices_issued_date;
                DROP INDEX IF EXISTS idx_payments_paid_at;

                ALTER TABLE invoices
                    DROP COLUMN IF EXISTS outstanding_balance,
                    DROP COLUMN IF EXISTS status,
                    DROP COLUMN IF EXISTS currency,
                    DROP COLUMN IF EXISTS due_date,
                    DROP COLUMN IF EXISTS client_id;
                """);
        }
    }
}
