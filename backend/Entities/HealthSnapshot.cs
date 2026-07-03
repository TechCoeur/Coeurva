namespace Coeurva.Api.Entities;

public class HealthSnapshot
{
    public long Id { get; set; }
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    public string Payload { get; set; } = string.Empty;
}
