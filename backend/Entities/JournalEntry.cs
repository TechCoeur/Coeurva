namespace Coeurva.Api.Entities;

public class JournalEntry : TenantedEntity
{
    public string EntryNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTimeOffset EntryDate { get; set; }
    public string? ChainHash { get; set; }
}
