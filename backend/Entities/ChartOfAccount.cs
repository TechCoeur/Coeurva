namespace Coeurva.Api.Entities;

public class ChartOfAccount : SoftDeletableEntity
{
    public string AccountCode { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string AccountType { get; set; } = string.Empty;
    public Guid? SubAccountId { get; set; }
    public Guid? ParentId { get; set; }
    public bool IsSystem { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public string TaxTreatment { get; set; } = "none";
    /// <summary>CRVA-96: null = derive from type/code/name (see CashFlowCalculator.DefaultCategory).</summary>
    public string? CashFlowCategory { get; set; }
}
