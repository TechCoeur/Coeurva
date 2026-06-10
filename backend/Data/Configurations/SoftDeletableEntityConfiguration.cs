using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

// Base configuration applied to every SoftDeletableEntity via AppDbContext.OnModelCreating.
// Maps IsDeleted → is_deleted (snake_case) to match all other column names in the schema.
public abstract class SoftDeletableEntityConfiguration<T> : IEntityTypeConfiguration<T>
    where T : SoftDeletableEntity
{
    public virtual void Configure(EntityTypeBuilder<T> builder)
    {
        builder.Property(e => e.IsDeleted)
               .HasColumnName("is_deleted")
               .HasDefaultValue(false);

        builder.Property(e => e.DeletedAt)
               .HasColumnName("deleted_at");
    }
}
