using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coeurva.Api.Data.Configurations;

public class BankTransactionConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> builder)
    {
        builder.ToTable("bank_transactions");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id");
        builder.Property(e => e.TenantId).HasColumnName("tenant_id");
        builder.Property(e => e.BankAccountName).HasColumnName("bank_account_name").IsRequired();
        builder.Property(e => e.TransactionDate).HasColumnName("transaction_date");
        builder.Property(e => e.Description).HasColumnName("description").IsRequired();
        builder.Property(e => e.Amount).HasColumnName("amount");
        builder.Property(e => e.Reference).HasColumnName("reference");
        builder.Property(e => e.IsReconciled).HasColumnName("is_reconciled").HasDefaultValue(false);
        builder.Property(e => e.MatchedJournalEntryId).HasColumnName("matched_journal_entry_id");
        builder.Property(e => e.ImportedAt).HasColumnName("imported_at");
    }
}
