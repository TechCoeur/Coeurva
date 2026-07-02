using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260703030000_AddRecurringScheduleSoftDelete")]
    public partial class AddRecurringScheduleSoftDelete : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.recurring_schedules
                    ADD COLUMN IF NOT EXISTS is_deleted BOOLEAN NOT NULL DEFAULT false,
                    ADD COLUMN IF NOT EXISTS deleted_at TIMESTAMPTZ,
                    ADD COLUMN IF NOT EXISTS deleted_by UUID;
                """);

            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_recurring_schedules_tenant_id_active
                    ON public.recurring_schedules (tenant_id) WHERE is_deleted = false;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS public.ix_recurring_schedules_tenant_id_active;");
            migrationBuilder.Sql("""
                ALTER TABLE public.recurring_schedules
                    DROP COLUMN IF EXISTS is_deleted,
                    DROP COLUMN IF EXISTS deleted_at,
                    DROP COLUMN IF EXISTS deleted_by;
                """);
        }
    }
}
