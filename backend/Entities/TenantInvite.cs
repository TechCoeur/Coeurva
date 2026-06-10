namespace Coeurva.Api.Entities;

public class TenantInvite : BaseEntity
{
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public Role Role { get; set; }

    /// <summary>One-time token for the invite-acceptance link.</summary>
    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary>pending | accepted | cancelled</summary>
    public string Status { get; set; } = "pending";

    public Guid? InvitedBy { get; set; }
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(7);

    public Tenant Tenant { get; set; } = null!;
}
