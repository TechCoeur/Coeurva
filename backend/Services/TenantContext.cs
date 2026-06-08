using Coeurva.Api.Entities;

namespace Coeurva.Api.Services;

public class TenantContext : ITenantContext
{
    public Tenant? Tenant { get; private set; }
    public Guid? TenantId => Tenant?.Id;
    public bool HasTenant => Tenant is not null;

    public void SetTenant(Tenant tenant) => Tenant = tenant;
}
