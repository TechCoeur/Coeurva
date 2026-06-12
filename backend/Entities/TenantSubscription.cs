namespace Coeurva.Api.Entities;

public class TenantSubscription : BaseEntity
{
    public Guid TenantId { get; set; }
    public string PlanTier { get; set; } = "free";
    public string? PayMongoSubscriptionId { get; set; }
    public string Status { get; set; } = "active";
    public DateTime? NextBillingDate { get; set; }
    public decimal? NextBillingAmountPhp { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
