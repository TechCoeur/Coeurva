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

    /// <summary>Tax Identification Number — encrypted at rest.</summary>
    [Pii]
    public string? Tin { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    /// <summary>Business contact email (separate from the owner's auth email).</summary>
    public string? ContactEmail { get; set; }

    /// <summary>Public URL of the business logo stored in Supabase Storage.</summary>
    public string? LogoUrl { get; set; }

    public bool OnboardingCompleted { get; set; } = false;

    /// <summary>Email of the support engineer who registered this tenant via the admin portal.</summary>
    public string? OnboardedByEmail { get; set; }

    public string? SuspensionReason { get; set; }
    public DateTime? SuspendedAt { get; set; }

    /// <summary>Plan tier temporarily forced by an admin override (bypasses subscription billing plan).</summary>
    public string? PlanOverrideTier { get; set; }
    public DateTime? PlanOverrideExpiresAt { get; set; }

    public ICollection<TenantInvite> Invites { get; set; } = [];
    public TenantSubscription? Subscription { get; set; }
    public ICollection<OnboardingToken> OnboardingTokens { get; set; } = [];
    public ICollection<OnboardingTicket> OnboardingTickets { get; set; } = [];
}
