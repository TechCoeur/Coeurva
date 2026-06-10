namespace Coeurva.Api.Entities;

/// <summary>
/// Base for all financial entities. Records are never hard-deleted;
/// set IsDeleted = true and call SaveChangesAsync instead.
/// </summary>
public abstract class SoftDeletableEntity : TenantedEntity
{
    public bool IsDeleted { get; set; } = false;
    public DateTimeOffset? DeletedAt { get; set; }
}
