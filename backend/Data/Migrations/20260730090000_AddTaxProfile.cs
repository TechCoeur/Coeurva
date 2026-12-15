using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-97: tenant tax profile (VAT-registered flag + configurable rates) and an optional per-invoice VAT classification.
    /// Rates are configuration, not constants — pending tax-advisor confirmation (OQ-104-2). Accessed via Dapper only, so no model snapshot change.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260730090000_AddTaxProfile")]
    public partial class AddTaxProfile : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS vat_registered boolean NOT NULL DEFAULT false;
                ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS vat_rate numeric(6,4) NOT NULL DEFAULT 0.12;
                ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS percentage_tax_rate numeric(6,4) NOT NULL DEFAULT 0.03;
                ALTER TABLE public.invoices ADD COLUMN IF NOT EXISTS vat_treatment text NULL;
                DO $$ BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_invoices_vat_treatment') THEN
                        ALTER TABLE public.invoices ADD CONSTRAINT ck_invoices_vat_treatment
                            CHECK (vat_treatment IS NULL OR vat_treatment IN ('vatable','zero_rated','exempt'));
                    END IF;
                END $$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.invoices DROP CONSTRAINT IF EXISTS ck_invoices_vat_treatment;
                ALTER TABLE public.invoices DROP COLUMN IF EXISTS vat_treatment;
                ALTER TABLE public.tenants DROP COLUMN IF EXISTS percentage_tax_rate;
                ALTER TABLE public.tenants DROP COLUMN IF EXISTS vat_rate;
                ALTER TABLE public.tenants DROP COLUMN IF EXISTS vat_registered;
                """);
        }
    }
}
