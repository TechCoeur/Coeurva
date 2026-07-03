namespace Coeurva.Api.Entities;

public class PlatformIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public string Service { get; set; } = string.Empty;
    public string Severity { get; set; } = "minor";
    public string Description { get; set; } = string.Empty;
    public int? DurationMinutes { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
