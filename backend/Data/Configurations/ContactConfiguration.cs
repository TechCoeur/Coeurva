using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class ContactConfiguration : SoftDeletableEntityConfiguration<Contact>
{
    public override void Configure(EntityTypeBuilder<Contact> builder)
    {
        base.Configure(builder);

        builder.ToTable("contacts");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id");
        builder.Property(e => e.FirstName).HasColumnName("first_name").IsRequired().HasMaxLength(255);
        builder.Property(e => e.LastName).HasColumnName("last_name").IsRequired().HasMaxLength(255);
        builder.Property(e => e.Email).HasColumnName("email").HasMaxLength(255);
        builder.Property(e => e.TenantId).HasColumnName("tenant_id");
        builder.Property(e => e.CreatedAt).HasColumnName("created_at");
        builder.Property(e => e.UpdatedAt).HasColumnName("updated_at");

        // PII columns stored as TEXT — ciphertext is longer than any plaintext max-length
        builder.Property(e => e.Phone).HasColumnName("phone").HasColumnType("text");
        builder.Property(e => e.GovernmentId).HasColumnName("government_id").HasColumnType("text");
        builder.Property(e => e.BankAccountNumber).HasColumnName("bank_account_number").HasColumnType("text");

        builder.Property(e => e.Address).HasColumnName("address").HasColumnType("text");
        builder.Property(e => e.Tin).HasColumnName("tin").HasColumnType("text");
        builder.Property(e => e.Notes).HasColumnName("notes").HasColumnType("text");
    }
}
