using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> entity)
    {
        entity.ToTable("exchange_rates");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.FromCurrencyId).HasColumnName("from_currency_id");
        entity.Property(e => e.ToCurrencyId).HasColumnName("to_currency_id");
        entity.Property(e => e.Rate).HasColumnName("rate").HasPrecision(18, 8);
        entity.Property(e => e.EffectiveDate).HasColumnName("effective_date");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

        entity.HasIndex(e => new { e.FromCurrencyId, e.ToCurrencyId, e.EffectiveDate }).IsUnique();

        entity.HasOne(e => e.FromCurrency)
              .WithMany(c => c.ExchangeRatesFrom)
              .HasForeignKey(e => e.FromCurrencyId)
              .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(e => e.ToCurrency)
              .WithMany(c => c.ExchangeRatesTo)
              .HasForeignKey(e => e.ToCurrencyId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
