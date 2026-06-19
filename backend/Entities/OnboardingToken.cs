namespace Coeurva.Api.Entities;

public class OnboardingToken : BaseEntity
{
    public Guid TenantId { get; set; }
    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary>cancel | wrong_info</summary>
    public string Action { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(7);
    public DateTime? UsedAt { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
