namespace Coeurva.Api.Entities;

public class TenantPlanHistory
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string PlanTier { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
