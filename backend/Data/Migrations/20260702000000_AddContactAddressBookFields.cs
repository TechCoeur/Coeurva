using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260702000000_AddContactAddressBookFields")]
    public partial class AddContactAddressBookFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.contacts
                    ADD COLUMN IF NOT EXISTS address TEXT,
                    ADD COLUMN IF NOT EXISTS tin TEXT,
                    ADD COLUMN IF NOT EXISTS notes TEXT;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE public.contacts
                    DROP COLUMN IF EXISTS address,
                    DROP COLUMN IF EXISTS tin,
                    DROP COLUMN IF EXISTS notes;
                """);
        }
    }
}
