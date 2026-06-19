namespace Coeurva.Api.Entities;

public class OnboardingTicket : BaseEntity
{
    public Guid TenantId { get; set; }

    /// <summary>Email of the support engineer who onboarded the tenant.</summary>
    public string AssignedToEmail { get; set; } = string.Empty;

    /// <summary>Freetext description from the tenant about what's wrong.</summary>
    public string? Message { get; set; }

    /// <summary>open | resolved</summary>
    public string Status { get; set; } = "open";

    public DateTime? ResolvedAt { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
