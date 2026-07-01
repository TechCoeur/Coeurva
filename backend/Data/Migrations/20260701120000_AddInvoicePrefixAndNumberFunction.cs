using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260701120000_AddInvoicePrefixAndNumberFunction")]
    public partial class AddInvoicePrefixAndNumberFunction : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.tenants
                    ADD COLUMN IF NOT EXISTS invoice_prefix TEXT NOT NULL DEFAULT 'INV';

                CREATE OR REPLACE FUNCTION generate_invoice_number(p_tenant_id UUID)
                RETURNS TEXT
                LANGUAGE plpgsql
                AS $func$
                DECLARE
                    v_year   INT := EXTRACT(YEAR FROM now())::INT;
                    v_prefix TEXT;
                    v_number INT;
                BEGIN
                    SELECT invoice_prefix INTO v_prefix
                    FROM public.tenants
                    WHERE id = p_tenant_id;

                    INSERT INTO invoice_sequences (tenant_id, year, last_number)
                    VALUES (p_tenant_id, v_year, 0)
                    ON CONFLICT (tenant_id, year) DO NOTHING;

                    SELECT last_number + 1 INTO v_number
                    FROM invoice_sequences
                    WHERE tenant_id = p_tenant_id AND year = v_year
                    FOR UPDATE;

                    UPDATE invoice_sequences
                    SET last_number = v_number
                    WHERE tenant_id = p_tenant_id AND year = v_year;

                    RETURN COALESCE(v_prefix, 'INV') || '-' || v_year::text || '-' || LPAD(v_number::text, 4, '0');
                END;
                $func$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS generate_invoice_number(UUID);

                ALTER TABLE public.tenants
                    DROP COLUMN IF EXISTS invoice_prefix;
                """);
        }
    }
}
