using Coeurva.Api.DTOs.Settings;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface ISettingsRepository
{
    Task<ProfileResponse?> GetProfileAsync(Guid tenantId);
    Task UpdateProfileAsync(Guid tenantId, UpdateProfileRequest request);
    Task UpdateLogoUrlAsync(Guid tenantId, string logoUrl);
    Task<string> GetInvoicePrefixAsync(Guid tenantId);
    Task UpdateInvoicePrefixAsync(Guid tenantId, string prefix);
}

public class SettingsRepository(DapperContext dapperContext) : ISettingsRepository
{
    public async Task<ProfileResponse?> GetProfileAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        var row = await conn.QuerySingleOrDefaultAsync(
            """
            SELECT name, tin, address, phone, contact_email, default_currency, logo_url, timezone
            FROM public.tenants WHERE id = @Id
            """,
            new { Id = tenantId });

        if (row is null) return null;

        return new ProfileResponse(
            BusinessName: row.name,
            Tin: row.tin,
            Address: row.address,
            Phone: row.phone,
            Email: row.contact_email,
            DefaultCurrency: row.default_currency,
            LogoUrl: row.logo_url,
            Timezone: row.timezone);
    }

    public async Task UpdateProfileAsync(Guid tenantId, UpdateProfileRequest request)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            """
            UPDATE public.tenants
            SET name             = @Name,
                tin              = @Tin,
                address          = @Address,
                phone            = @Phone,
                contact_email    = @ContactEmail,
                default_currency = @DefaultCurrency,
                updated_at       = NOW()
            WHERE id = @Id
            """,
            new
            {
                Name = request.BusinessName,
                request.Tin,
                request.Address,
                request.Phone,
                ContactEmail = request.Email,
                request.DefaultCurrency,
                Id = tenantId,
            });
    }

    public async Task UpdateLogoUrlAsync(Guid tenantId, string logoUrl)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE public.tenants SET logo_url = @LogoUrl, updated_at = NOW() WHERE id = @Id",
            new { LogoUrl = logoUrl, Id = tenantId });
    }

    public async Task<string> GetInvoicePrefixAsync(Guid tenantId)
    {
        using var conn = dapperContext.CreateConnection();
        return await conn.ExecuteScalarAsync<string>(
            "SELECT invoice_prefix FROM public.tenants WHERE id = @Id",
            new { Id = tenantId });
    }

    public async Task UpdateInvoicePrefixAsync(Guid tenantId, string prefix)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE public.tenants SET invoice_prefix = @Prefix, updated_at = NOW() WHERE id = @Id",
            new { Prefix = prefix, Id = tenantId });
    }
}
