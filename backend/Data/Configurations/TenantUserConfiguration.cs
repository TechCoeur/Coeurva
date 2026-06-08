using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class TenantUserConfiguration : IEntityTypeConfiguration<TenantUser>
{
    public void Configure(EntityTypeBuilder<TenantUser> entity)
    {
        entity.ToTable("tenant_users");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.UserId).HasColumnName("user_id");
        entity.Property(e => e.Role).HasColumnName("role").HasConversion<string>();
        entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

        entity.HasIndex(e => new { e.TenantId, e.UserId }).IsUnique();

        entity.HasOne(e => e.Tenant)
              .WithMany()
              .HasForeignKey(e => e.TenantId)
              .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(e => e.User)
              .WithMany(u => u.TenantUsers)
              .HasForeignKey(e => e.UserId)
              .OnDelete(DeleteBehavior.Cascade);
    }
}
