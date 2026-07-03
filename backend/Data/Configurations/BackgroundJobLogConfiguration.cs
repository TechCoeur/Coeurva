using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class BackgroundJobLogConfiguration : IEntityTypeConfiguration<BackgroundJobLog>
{
    public void Configure(EntityTypeBuilder<BackgroundJobLog> entity)
    {
        entity.ToTable("background_job_log");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.JobType).HasColumnName("job_type").IsRequired().HasMaxLength(100);
        entity.Property(e => e.Status).HasColumnName("status").IsRequired().HasMaxLength(20).HasDefaultValue("running");
        entity.Property(e => e.StartedAt).HasColumnName("started_at");
        entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
        entity.Property(e => e.ErrorMessage).HasColumnName("error_message");

        entity.HasIndex(e => new { e.JobType, e.StartedAt })
            .IsDescending(false, true);
    }
}
