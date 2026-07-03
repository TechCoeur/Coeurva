using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class PlatformIncidentConfiguration : IEntityTypeConfiguration<PlatformIncident>
{
    public void Configure(EntityTypeBuilder<PlatformIncident> entity)
    {
        entity.ToTable("platform_incidents");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");
        entity.Property(e => e.Service).HasColumnName("service").IsRequired().HasMaxLength(100);
        entity.Property(e => e.Severity).HasColumnName("severity").IsRequired().HasMaxLength(20).HasDefaultValue("minor");
        entity.Property(e => e.Description).HasColumnName("description").IsRequired();
        entity.Property(e => e.DurationMinutes).HasColumnName("duration_minutes");
        entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");

        entity.HasIndex(e => e.OccurredAt).IsDescending();
    }
}
