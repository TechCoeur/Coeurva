namespace Coeurva.Api.Entities;

public class Tenant : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    /// <summary>The Supabase auth user ID of the tenant owner.</summary>
    public Guid? OwnerId { get; set; }

    /// <summary>ISO 4217 currency code used as the default for this tenant.</summary>
    public string DefaultCurrency { get; set; } = "PHP";
}
