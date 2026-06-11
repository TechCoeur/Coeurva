namespace Coeurva.Api.Authorization;

public static class CoeurvaClaimTypes
{
    public const string TenantRole = "coeurva:tenant_role";
    public const string TenantId = "coeurva:tenant_id";

    // Supabase app_metadata claim set on TechCoeur admin accounts
    public const string TechcoeurAdmin = "techcoeur_admin";
}
