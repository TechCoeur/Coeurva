using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> entity)
    {
        entity.ToTable("audit_logs");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.SubAccountId).HasColumnName("sub_account_id");
        entity.Property(e => e.UserId).HasColumnName("user_id");
        entity.Property(e => e.Action).HasColumnName("action").IsRequired().HasMaxLength(100);
        entity.Property(e => e.EntityType).HasColumnName("entity_type").IsRequired().HasMaxLength(100);
        entity.Property(e => e.EntityId).HasColumnName("entity_id");
        entity.Property(e => e.BeforeSnapshot).HasColumnName("before_snapshot").HasColumnType("jsonb");
        entity.Property(e => e.AfterSnapshot).HasColumnName("after_snapshot").HasColumnType("jsonb");
        entity.Property(e => e.IpAddress).HasColumnName("ip_address").HasMaxLength(45);
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");

        entity.HasIndex(e => e.TenantId);
        entity.HasIndex(e => e.CreatedAt);
        entity.HasIndex(e => new { e.EntityType, e.EntityId });
    }
}
