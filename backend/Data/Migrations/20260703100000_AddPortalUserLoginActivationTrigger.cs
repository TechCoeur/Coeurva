using Coeurva.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coeurva.Api.Data.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20260703100000_AddPortalUserLoginActivationTrigger")]
    public partial class AddPortalUserLoginActivationTrigger : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Fires when Supabase records a sign-in (auth.users.last_sign_in_at changes).
            // For portal staff, this is the moment an invite is accepted: it flips the
            // pending admin_users row active, stamps last_login_at, and grants the
            // techcoeur_admin app_metadata claim the JWT-based AdminOnly policy checks for.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.handle_portal_user_login()
                RETURNS trigger
                LANGUAGE plpgsql
                SECURITY DEFINER
                SET search_path = public
                AS $func$
                BEGIN
                    IF EXISTS (SELECT 1 FROM public.admin_users WHERE id = NEW.id) THEN
                        UPDATE auth.users
                        SET raw_app_meta_data = raw_app_meta_data || jsonb_build_object('techcoeur_admin', true)
                        WHERE id = NEW.id;

                        UPDATE public.admin_users
                        SET is_active = true,
                            last_login_at = now()
                        WHERE id = NEW.id;
                    END IF;

                    RETURN NEW;
                END;
                $func$;

                DROP TRIGGER IF EXISTS on_portal_user_login ON auth.users;

                CREATE TRIGGER on_portal_user_login
                    AFTER UPDATE OF last_sign_in_at ON auth.users
                    FOR EACH ROW
                    WHEN (NEW.last_sign_in_at IS DISTINCT FROM OLD.last_sign_in_at)
                    EXECUTE FUNCTION public.handle_portal_user_login();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS on_portal_user_login ON auth.users;
                DROP FUNCTION IF EXISTS public.handle_portal_user_login();
                """);
        }
    }
}
