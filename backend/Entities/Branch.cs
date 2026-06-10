namespace Coeurva.Api.Entities;

public class Branch : SoftDeletableEntity
{
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsMain { get; set; } = false;
    public bool IsActive { get; set; } = true;
}
