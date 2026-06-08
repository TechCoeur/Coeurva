namespace Coeurva.Api.Entities;

public class Currency : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public int DecimalPlaces { get; set; } = 2;
    public bool IsActive { get; set; } = true;

    public ICollection<ExchangeRate> ExchangeRatesFrom { get; set; } = [];
    public ICollection<ExchangeRate> ExchangeRatesTo { get; set; } = [];
}
