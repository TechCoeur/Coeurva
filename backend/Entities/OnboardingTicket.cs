namespace Coeurva.Api.Entities;

public class OnboardingTicket : BaseEntity
{
    public Guid TenantId { get; set; }

    /// <summary>Email of the support engineer who onboarded the tenant.</summary>
    public string AssignedToEmail { get; set; } = string.Empty;

    /// <summary>Freetext description from the tenant about what's wrong.</summary>
    public string? Message { get; set; }

    /// <summary>Preferred email the tenant wants to use instead of the one on file.</summary>
    public string? RequestedEmail { get; set; }

    /// <summary>open | resolved</summary>
    public string Status { get; set; } = "open";

    public DateTime? ResolvedAt { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
