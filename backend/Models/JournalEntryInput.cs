namespace Coeurva.Api.Models;

public sealed record JournalEntryInput(
    Guid TenantId,
    Guid CreatedBy,
    DateOnly EntryDate,
    string? Description,
    string? ReferenceType,
    Guid? ReferenceId,
    Guid? SubAccountId,
    IReadOnlyList<JournalEntryLineInput> Lines
);
