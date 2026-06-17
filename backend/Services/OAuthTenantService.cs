using System.Text.RegularExpressions;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Services;

public class OAuthTenantService(
    AppDbContext db,
    IChartOfAccountsSeeder coaSeeder,
    ILogger<OAuthTenantService> logger) : IOAuthTenantService
{
    public async Task<(bool IsNew, Guid TenantId, bool OnboardingCompleted, string Slug)> EnsureTenantAsync(Guid ownerId, string displayName, string email)
    {
        var existing = await db.Tenants
            .AsNoTracking()
            .Where(t => t.OwnerId == ownerId)
            .Select(t => new { t.Id, t.OnboardingCompleted, t.Slug })
            .FirstOrDefaultAsync();

        if (existing is not null)
            return (IsNew: false, TenantId: existing.Id, OnboardingCompleted: existing.OnboardingCompleted, Slug: existing.Slug);

        var now      = DateTime.UtcNow;
        var tenantId = Guid.NewGuid();
        var slug     = GenerateSlug(displayName, tenantId);

        // Upsert user record so tenant_users FK is satisfied.
        var existingUser = await db.Set<User>().FindAsync(ownerId);
        if (existingUser is null)
        {
            db.Set<User>().Add(new User
            {
                Id        = ownerId,
                Email     = email,
                FullName  = displayName,
                IsActive  = true,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        db.Tenants.Add(new Tenant
        {
            Id              = tenantId,
            Name            = displayName,
            Slug            = slug,
            OwnerId         = ownerId,
            DefaultCurrency = "PHP",
            IsActive        = true,
        });

        db.Set<UserRole>().Add(new UserRole
        {
            Id       = Guid.NewGuid(),
            UserId   = ownerId,
            TenantId = tenantId,
            Role     = Role.Owner,
        });

        db.Set<TenantUser>().Add(new TenantUser
        {
            Id       = Guid.NewGuid(),
            UserId   = ownerId,
            TenantId = tenantId,
            Role     = Role.Owner,
            IsActive = true,
        });

        await db.SaveChangesAsync();

        try
        {
            await coaSeeder.SeedAsync(tenantId);
        }
        catch (Exception ex)
        {
            // CoA seeding is best-effort — tenant creation must not fail because of it.
            // The user can set up their chart of accounts manually if seeding failed.
            logger.LogError(ex, "CoA seeding failed for tenant {TenantId}; tenant was still created", tenantId);
        }

        logger.LogInformation(
            "Tenant {TenantId} created via OAuth for owner {OwnerId}", tenantId, ownerId);

        return (IsNew: true, TenantId: tenantId, OnboardingCompleted: false, Slug: slug);
    }

    /// <summary>
    /// Generates a URL-safe slug from a display name, suffixed with the first 6 chars
    /// of a base-64-encoded tenant ID to guarantee DB uniqueness.
    /// </summary>
    public static string GenerateSlug(string name, Guid tenantId)
    {
        var suffix = Convert.ToBase64String(tenantId.ToByteArray())
            .Replace("/", "").Replace("+", "").Replace("=", "")[..6]
            .ToLowerInvariant();

        var slug = name.ToLowerInvariant();
        slug = Regex.Replace(slug, @"[^a-z0-9\s-]", "");
        slug = Regex.Replace(slug, @"\s+", "-");
        slug = slug.Trim('-');
        if (slug.Length > 60) slug = slug[..60].TrimEnd('-');
        if (slug.Length == 0) slug = "business";

        return $"{slug}-{suffix}";
    }
}
