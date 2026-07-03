namespace Coeurva.Api.Entities;

public class AppError
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string ErrorType { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? StackTrace { get; set; }
    public int? HttpStatus { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
