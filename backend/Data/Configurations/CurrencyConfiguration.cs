using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    // Stable seed IDs so migrations are deterministic
    public static readonly Guid PhpId = new("10000000-0000-0000-0000-000000000001");
    public static readonly Guid UsdId = new("10000000-0000-0000-0000-000000000002");
    public static readonly Guid EurId = new("10000000-0000-0000-0000-000000000003");
    public static readonly Guid GbpId = new("10000000-0000-0000-0000-000000000004");
    public static readonly Guid SgdId = new("10000000-0000-0000-0000-000000000005");
    public static readonly Guid JpyId = new("10000000-0000-0000-0000-000000000006");

    private static readonly DateTime SeedDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<Currency> entity)
    {
        entity.ToTable("currencies");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.Code).HasColumnName("code").IsRequired().HasMaxLength(3);
        entity.Property(e => e.Name).HasColumnName("name").IsRequired().HasMaxLength(100);
        entity.Property(e => e.Symbol).HasColumnName("symbol").IsRequired().HasMaxLength(10);
        entity.Property(e => e.DecimalPlaces).HasColumnName("decimal_places").HasDefaultValue(2);
        entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        entity.HasIndex(e => e.Code).IsUnique();

        entity.HasData(
            new Currency { Id = PhpId, Code = "PHP", Name = "Philippine Peso",   Symbol = "₱", DecimalPlaces = 2, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate },
            new Currency { Id = UsdId, Code = "USD", Name = "US Dollar",          Symbol = "$", DecimalPlaces = 2, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate },
            new Currency { Id = EurId, Code = "EUR", Name = "Euro",               Symbol = "€", DecimalPlaces = 2, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate },
            new Currency { Id = GbpId, Code = "GBP", Name = "British Pound",      Symbol = "£", DecimalPlaces = 2, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate },
            new Currency { Id = SgdId, Code = "SGD", Name = "Singapore Dollar",   Symbol = "S$", DecimalPlaces = 2, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate },
            new Currency { Id = JpyId, Code = "JPY", Name = "Japanese Yen",       Symbol = "¥", DecimalPlaces = 0, IsActive = true, CreatedAt = SeedDate, UpdatedAt = SeedDate }
        );
    }
}
