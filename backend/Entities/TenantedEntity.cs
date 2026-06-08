namespace Coeurva.Api.Entities;

public abstract class TenantedEntity : BaseEntity
{
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
}
