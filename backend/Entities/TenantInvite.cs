namespace Coeurva.Api.Entities;

public class TenantInvite : BaseEntity
{
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public Role Role { get; set; }

    /// <summary>One-time token for the future invite-acceptance link.</summary>
    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary>pending | accepted | revoked</summary>
    public string Status { get; set; } = "pending";

    public Tenant Tenant { get; set; } = null!;
}
