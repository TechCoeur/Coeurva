namespace Coeurva.Api.Entities;

public class JournalEntryLine : SoftDeletableEntity
{
    public Guid JournalEntryId { get; set; }
    public Guid ChartOfAccountId { get; set; }
    public Guid AccountId { get; set; }
    public Guid? SubAccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public long DebitAmount { get; set; }
    public long CreditAmount { get; set; }
    public string? Description { get; set; }
}
