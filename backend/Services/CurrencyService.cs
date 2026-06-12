namespace Coeurva.Api.Services;

public interface ICurrencyService
{
    long ToPhpCentavos(decimal amount, string? currency = null);
}

/// <summary>
/// Converts monetary amounts to PHP centavos for API responses.
/// FX rates are static placeholders; replace with a live-rate feed when needed.
/// </summary>
public sealed class CurrencyService : ICurrencyService
{
    private static readonly Dictionary<string, decimal> _ratestoPhp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PHP"] = 1m,
        ["USD"] = 56m,
        ["SGD"] = 41m,
        ["EUR"] = 62m,
        ["GBP"] = 72m,
        ["JPY"] = 0.38m,
        ["AUD"] = 37m,
        ["HKD"] = 7.2m,
    };

    public long ToPhpCentavos(decimal amount, string? currency = null)
    {
        var rate = currency is not null && _ratestoPhp.TryGetValue(currency, out var r) ? r : 1m;
        return (long)Math.Round(amount * rate * 100, MidpointRounding.AwayFromZero);
    }
}
