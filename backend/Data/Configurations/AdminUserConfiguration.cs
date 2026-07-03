using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class AdminUserConfiguration : IEntityTypeConfiguration<AdminUser>
{
    public void Configure(EntityTypeBuilder<AdminUser> entity)
    {
        entity.ToTable("admin_users");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(e => e.FullName).HasColumnName("full_name").IsRequired().HasMaxLength(200);
        entity.Property(e => e.Email).HasColumnName("email").IsRequired().HasMaxLength(255);
        entity.Property(e => e.PortalRole).HasColumnName("portal_role").IsRequired().HasMaxLength(20).HasDefaultValue("support_agent");
        entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        entity.Property(e => e.CreatedBy).HasColumnName("created_by");
        entity.Property(e => e.SuspensionReason).HasColumnName("suspension_reason");
        entity.Property(e => e.SuspendedAt).HasColumnName("suspended_at");

        entity.HasOne<AdminUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedBy)
            .HasPrincipalKey(e => e.Id)
            .OnDelete(DeleteBehavior.SetNull);

        entity.HasIndex(e => e.Email).IsUnique();
    }
}
