using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>CRVA-99: vendors, bills, bill lines and bill payments. Accessed via Dapper only (no model-snapshot change). TIN and bank number are stored encrypted.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260801090000_AddVendorsAndBills")]
    public partial class AddVendorsAndBills : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS public.vendors (
                    id            uuid PRIMARY KEY,
                    tenant_id     uuid NOT NULL,
                    sub_account_id uuid NULL,
                    name          text NOT NULL,
                    contact_name  text NULL,
                    email         text NULL,
                    phone         text NULL,
                    address       text NULL,
                    tin           text NULL,
                    bank_name     text NULL,
                    bank_account_number text NULL,
                    payment_terms_days integer NOT NULL DEFAULT 30 CHECK (payment_terms_days BETWEEN 0 AND 365),
                    notes         text NULL,
                    is_deleted    boolean NOT NULL DEFAULT false,
                    deleted_at    timestamptz NULL,
                    created_at    timestamptz NOT NULL DEFAULT now(),
                    updated_at    timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_vendors_tenant ON public.vendors (tenant_id) WHERE is_deleted = false;
                CREATE UNIQUE INDEX IF NOT EXISTS ux_vendors_tenant_name ON public.vendors (tenant_id, lower(name)) WHERE is_deleted = false;

                CREATE TABLE IF NOT EXISTS public.bills (
                    id            uuid PRIMARY KEY,
                    tenant_id     uuid NOT NULL,
                    sub_account_id uuid NULL,
                    vendor_id     uuid NOT NULL REFERENCES public.vendors(id),
                    bill_number   text NOT NULL,
                    bill_date     date NOT NULL,
                    due_date      date NOT NULL,
                    currency      text NOT NULL DEFAULT 'PHP',
                    fx_rate       numeric(18,8) NOT NULL DEFAULT 1 CHECK (fx_rate > 0),
                    total_amount  numeric(18,2) NOT NULL CHECK (total_amount >= 0),
                    amount_paid   numeric(18,2) NOT NULL DEFAULT 0,
                    total_php_centavos bigint NOT NULL DEFAULT 0,
                    paid_php_centavos  bigint NOT NULL DEFAULT 0,
                    status        text NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','open','partially_paid','paid','void')),
                    notes         text NULL,
                    approved_at   timestamptz NULL,
                    approved_by   uuid NULL,
                    voided_at     timestamptz NULL,
                    voided_by     uuid NULL,
                    void_reason   text NULL,
                    created_by    uuid NULL,
                    is_deleted    boolean NOT NULL DEFAULT false,
                    created_at    timestamptz NOT NULL DEFAULT now(),
                    updated_at    timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_bills_tenant_status_due ON public.bills (tenant_id, status, due_date) WHERE is_deleted = false;
                CREATE INDEX IF NOT EXISTS ix_bills_vendor ON public.bills (vendor_id);
                CREATE UNIQUE INDEX IF NOT EXISTS ux_bills_vendor_number ON public.bills (tenant_id, vendor_id, lower(bill_number)) WHERE is_deleted = false AND status <> 'void';

                CREATE TABLE IF NOT EXISTS public.bill_line_items (
                    id           uuid PRIMARY KEY,
                    tenant_id    uuid NOT NULL,
                    bill_id      uuid NOT NULL REFERENCES public.bills(id) ON DELETE CASCADE,
                    description  text NOT NULL,
                    account_code text NOT NULL,
                    amount       numeric(18,2) NOT NULL CHECK (amount > 0),
                    sort_order   integer NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS ix_bill_lines_bill ON public.bill_line_items (bill_id);

                CREATE TABLE IF NOT EXISTS public.bill_payments (
                    id            uuid PRIMARY KEY,
                    tenant_id     uuid NOT NULL,
                    bill_id       uuid NOT NULL REFERENCES public.bills(id),
                    amount        numeric(18,2) NOT NULL CHECK (amount > 0),
                    amount_php_centavos bigint NOT NULL,
                    paid_at       date NOT NULL,
                    method        text NOT NULL DEFAULT 'bank_transfer',
                    reference     text NULL,
                    cash_account_code text NOT NULL DEFAULT '1010',
                    is_voided     boolean NOT NULL DEFAULT false,
                    voided_at     timestamptz NULL,
                    created_by    uuid NULL,
                    created_at    timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_bill_payments_bill ON public.bill_payments (bill_id);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS public.bill_payments;
                DROP TABLE IF EXISTS public.bill_line_items;
                DROP TABLE IF EXISTS public.bills;
                DROP TABLE IF EXISTS public.vendors;
                """);
        }
    }
}
