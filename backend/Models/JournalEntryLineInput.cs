namespace Coeurva.Api.Models;

public sealed record JournalEntryLineInput(
    Guid AccountId,
    long DebitAmount,
    long CreditAmount,
    string? Description = null
);
