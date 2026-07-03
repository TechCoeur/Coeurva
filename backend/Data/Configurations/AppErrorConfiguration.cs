using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class AppErrorConfiguration : IEntityTypeConfiguration<AppError>
{
    public void Configure(EntityTypeBuilder<AppError> entity)
    {
        entity.ToTable("app_errors");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.ErrorType).HasColumnName("error_type").IsRequired().HasMaxLength(100);
        entity.Property(e => e.Source).HasColumnName("source").IsRequired().HasMaxLength(255);
        entity.Property(e => e.Message).HasColumnName("message").IsRequired();
        entity.Property(e => e.StackTrace).HasColumnName("stack_trace");
        entity.Property(e => e.HttpStatus).HasColumnName("http_status");
        entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");

        entity.HasIndex(e => new { e.TenantId, e.OccurredAt })
            .IsDescending(false, true);
    }
}
