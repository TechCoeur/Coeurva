namespace Coeurva.Api.Entities;

public class User : BaseEntity
{
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<TenantUser> TenantUsers { get; set; } = [];
}
