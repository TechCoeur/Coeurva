namespace Coeurva.Api.Entities;

public class SubAccount : SoftDeletableEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}
