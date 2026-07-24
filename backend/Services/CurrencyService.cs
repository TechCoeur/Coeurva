using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public interface ICurrencyService
{
    long ToPhpCentavos(decimal amount, string? currency = null);
    long ConvertToPhp(long amount, string currency, Dictionary<string, decimal> rates);
    string FormatAmount(long centavos, string currency);
    Task<Dictionary<string, decimal>> GetLatestRatesAsync();
    Task<DateTime?> GetRateLastUpdatedAsync();
}

/// <summary>
/// Converts monetary amounts to PHP centavos and formats amounts for display.
/// ToPhpCentavos uses static placeholder rates; GetLatestRatesAsync reads live rates
/// from public.exchange_rates for callers that need up-to-date conversion.
/// </summary>
public sealed class CurrencyService(DapperContext dapperContext) : ICurrencyService
{
    private static readonly Dictionary<string, decimal> _ratesToPhp = new(StringComparer.OrdinalIgnoreCase)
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

    private static readonly Dictionary<string, string> _symbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PHP"] = "₱",
        ["USD"] = "$",
        ["EUR"] = "€",
        ["GBP"] = "£",
        ["SGD"] = "S$",
        ["AUD"] = "A$",
    };

    public long ToPhpCentavos(decimal amount, string? currency = null)
    {
        var rate = currency is not null && _ratesToPhp.TryGetValue(currency, out var r) ? r : 1m;
        return (long)Math.Round(amount * rate * 100, MidpointRounding.AwayFromZero);
    }

    public long ConvertToPhp(long amount, string currency, Dictionary<string, decimal> rates)
    {
        var rate = rates.TryGetValue(currency, out var r) ? r : 1m;
        return (long)Math.Round(amount * rate, MidpointRounding.AwayFromZero);
    }

    public string FormatAmount(long centavos, string currency)
    {
        var symbol = _symbols.TryGetValue(currency, out var s) ? s : $"{currency} ";
        var amount = centavos / 100m;
        return $"{symbol}{amount:N2}";
    }

    /// <summary>Latest known rate to PHP per currency code, keyed by ISO code (e.g. "USD" → 56m).</summary>
    public async Task<Dictionary<string, decimal>> GetLatestRatesAsync()
    {
        const string sql = """
            SELECT c.code AS Code, er.rate AS Rate
            FROM exchange_rates er
            JOIN currencies c ON c.id = er.from_currency_id
            JOIN currencies php ON php.id = er.to_currency_id AND php.code = 'PHP'
            WHERE er.effective_date = (
                SELECT MAX(er2.effective_date)
                FROM exchange_rates er2
                WHERE er2.from_currency_id = er.from_currency_id
                  AND er2.to_currency_id = er.to_currency_id
            )
            """;

        using var conn = dapperContext.CreateConnection();
        var rows = await conn.QueryAsync<(string Code, decimal Rate)>(sql);

        var rates = rows.ToDictionary(row => row.Code, row => row.Rate, StringComparer.OrdinalIgnoreCase);
        rates["PHP"] = 1m;
        return rates;
    }

    /// <summary>UTC timestamp of the most recently updated exchange rate row, or null if none exist.</summary>
    public async Task<DateTime?> GetRateLastUpdatedAsync()
    {
        const string sql = "SELECT MAX(updated_at) FROM exchange_rates";

        using var conn = dapperContext.CreateConnection();
        return await conn.ExecuteScalarAsync<DateTime?>(sql);
    }
}
