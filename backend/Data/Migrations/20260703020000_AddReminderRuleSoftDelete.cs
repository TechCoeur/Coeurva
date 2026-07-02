using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260703020000_AddReminderRuleSoftDelete")]
    public partial class AddReminderRuleSoftDelete : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.reminder_rules
                    ADD COLUMN IF NOT EXISTS is_deleted BOOLEAN NOT NULL DEFAULT false;
                """);

            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_reminder_rules_tenant_id_active
                    ON public.reminder_rules (tenant_id) WHERE is_deleted = false;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS public.ix_reminder_rules_tenant_id_active;");
            migrationBuilder.Sql("ALTER TABLE public.reminder_rules DROP COLUMN IF EXISTS is_deleted;");
        }
    }
}
