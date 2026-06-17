namespace Coeurva.Api.Entities;

public class BankTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string BankAccountName { get; set; } = string.Empty;
    public DateOnly TransactionDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string? Reference { get; set; }
    public bool IsReconciled { get; set; }
    public Guid? MatchedJournalEntryId { get; set; }
    public DateTime ImportedAt { get; set; } = DateTime.UtcNow;
}
