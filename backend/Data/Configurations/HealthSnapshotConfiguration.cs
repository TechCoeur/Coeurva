using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class HealthSnapshotConfiguration : IEntityTypeConfiguration<HealthSnapshot>
{
    public void Configure(EntityTypeBuilder<HealthSnapshot> entity)
    {
        entity.ToTable("health_snapshots");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
        entity.Property(e => e.CheckedAt).HasColumnName("checked_at");
        entity.Property(e => e.Payload).HasColumnName("payload").HasColumnType("jsonb");

        entity.HasIndex(e => e.CheckedAt).IsDescending();
    }
}
