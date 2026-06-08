namespace Coeurva.Api.Entities;

public class UserRole : BaseEntity
{
    // Supabase Auth user ID
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public Role Role { get; set; }
    public Tenant Tenant { get; set; } = null!;
}
