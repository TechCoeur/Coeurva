namespace Coeurva.Api.Entities;

public class ChartOfAccount : SoftDeletableEntity
{
    public string AccountCode { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string AccountType { get; set; } = string.Empty;
    public Guid? SubAccountId { get; set; }
}
