namespace Coeurva.Api.Entities;

public class Tenant : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public Guid? OwnerId { get; set; }

    /// <summary>ISO 4217 currency code used as the default for this tenant.</summary>
    public string DefaultCurrency { get; set; } = "PHP";

    /// <summary>Legal/registration type of the business (e.g. Sole Proprietor, Corporation).</summary>
    public string? BusinessType { get; set; }

    /// <summary>IANA timezone identifier (e.g. Asia/Manila).</summary>
    public string Timezone { get; set; } = "Asia/Manila";

    public ICollection<TenantInvite> Invites { get; set; } = [];
}
