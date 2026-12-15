using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    /// <summary>
    /// CRVA-96: optional per-account cash-flow category override. NULL = derived default (type/code/name),
    /// so existing accounts need no backfill and the down-migration only drops the column.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20260729090000_AddCashFlowCategory")]
    public partial class AddCashFlowCategory : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.chart_of_accounts ADD COLUMN IF NOT EXISTS cash_flow_category text NULL;
                DO $$ BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_coa_cash_flow_category') THEN
                        ALTER TABLE public.chart_of_accounts ADD CONSTRAINT ck_coa_cash_flow_category
                            CHECK (cash_flow_category IS NULL OR cash_flow_category IN
                                ('cash','working_capital','non_cash','investing','financing','excluded'));
                    END IF;
                END $$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.chart_of_accounts DROP CONSTRAINT IF EXISTS ck_coa_cash_flow_category;
                ALTER TABLE public.chart_of_accounts DROP COLUMN IF EXISTS cash_flow_category;
                """);
        }
    }
}
