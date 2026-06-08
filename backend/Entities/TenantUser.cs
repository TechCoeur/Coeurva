namespace Coeurva.Api.Entities;

public class TenantUser : BaseEntity
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;

    public Tenant Tenant { get; set; } = null!;
    public User User { get; set; } = null!;
}
