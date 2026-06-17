namespace Coeurva.Api.Services;

public interface IOAuthTenantService
{
    /// <summary>
    /// Looks up the tenant owned by <paramref name="ownerId"/>.
    /// Creates one (using <paramref name="displayName"/> as the business name) if none exists.
    /// </summary>
    /// <returns>
    /// <c>IsNew = true</c> when a tenant was just created; <c>false</c> when one already existed.
    /// <c>OnboardingCompleted</c> reflects whether the tenant has finished the setup wizard.
    /// </returns>
    Task<(bool IsNew, Guid TenantId, bool OnboardingCompleted, string Slug)> EnsureTenantAsync(Guid ownerId, string displayName, string email);
}
