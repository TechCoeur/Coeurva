using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> entity)
    {
        entity.ToTable("branches");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.Name).HasColumnName("name").IsRequired().HasMaxLength(255);
        entity.Property(e => e.Code).HasColumnName("code").IsRequired().HasMaxLength(20);
        entity.Property(e => e.Address).HasColumnName("address").HasMaxLength(500);
        entity.Property(e => e.IsMain).HasColumnName("is_main").HasDefaultValue(false);
        entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

        entity.HasIndex(e => new { e.TenantId, e.Code }).IsUnique();

        entity.HasOne(e => e.Tenant)
              .WithMany()
              .HasForeignKey(e => e.TenantId)
              .OnDelete(DeleteBehavior.Cascade);
    }
}
