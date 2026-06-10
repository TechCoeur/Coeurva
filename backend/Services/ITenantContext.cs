using Coeurva.Api.Entities;

namespace Coeurva.Api.Services;

public interface ITenantContext
{
    Tenant? Tenant { get; }
    Guid? TenantId { get; }
    bool HasTenant { get; }
    Guid? ActiveSubAccountId { get; }
    void SetTenant(Tenant tenant);
    void SetSubAccountId(Guid? subAccountId);
}
