namespace Coeurva.Api.Entities;

public class Contact : SoftDeletableEntity
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Email { get; set; }

    [Pii]
    public string? Phone { get; set; }

    [Pii]
    public string? GovernmentId { get; set; }

    [Pii]
    public string? BankAccountNumber { get; set; }

    public string? Address { get; set; }

    [Pii]
    public string? Tin { get; set; }

    public string? Notes { get; set; }

    public Guid? SubAccountId { get; set; }
}
