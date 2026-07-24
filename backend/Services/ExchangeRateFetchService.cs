using System.Text.Json;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Services;

/// <summary>
/// Daily job that pulls PHP-based rates from ExchangeRate-API and upserts them into
/// exchange_rates (keyed by from_currency_id/to_currency_id/effective_date = today).
/// Runs at 16:05 UTC (00:05 PHT). On failure, existing rates are left untouched.
/// </summary>
public class ExchangeRateFetchService(
    IHttpClientFactory httpClientFactory,
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ExchangeRateFetchService> logger) : BackgroundService
{
    private static readonly string[] TargetCurrencyCodes = ["USD", "SGD", "AUD", "EUR", "GBP"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow), stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await FetchAndStoreRatesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Exchange rate fetch failed.");
                using var errorScope = scopeFactory.CreateScope();
                var errorLoggingService = errorScope.ServiceProvider.GetRequiredService<IErrorLoggingService>();
                await errorLoggingService.LogAsync(null, ex.GetType().Name, nameof(ExchangeRateFetchService), ex.Message, ex.StackTrace, null, stoppingToken);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one fetch-and-upsert cycle immediately. Used by the daily timer and by the manual refresh endpoint.</summary>
    public async Task FetchAndStoreRatesAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var backgroundJobLogService = scope.ServiceProvider.GetRequiredService<IBackgroundJobLogService>();
        var jobLogId = await backgroundJobLogService.StartAsync(nameof(ExchangeRateFetchService), cancellationToken);

        try
        {
            var rates = await FetchRatesFromApiAsync(cancellationToken);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await UpsertRatesAsync(db, rates, cancellationToken);
            await backgroundJobLogService.CompleteAsync(jobLogId, cancellationToken);
        }
        catch (Exception ex)
        {
            await backgroundJobLogService.FailAsync(jobLogId, ex.Message, cancellationToken);
            throw;
        }
    }

    private async Task<Dictionary<string, decimal>> FetchRatesFromApiAsync(CancellationToken cancellationToken)
    {
        var apiKey = configuration["EXCHANGERATE_API_KEY"]
            ?? throw new InvalidOperationException("EXCHANGERATE_API_KEY is not configured.");

        var httpClient = httpClientFactory.CreateClient("ExchangeRateApi");
        using var response = await httpClient.GetAsync($"https://v6.exchangerate-api.com/v6/{apiKey}/latest/PHP", cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var conversionRates = doc.RootElement.GetProperty("conversion_rates");

        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in TargetCurrencyCodes)
        {
            if (conversionRates.TryGetProperty(code, out var rateElement))
                rates[code] = rateElement.GetDecimal();
        }

        return rates;
    }

    private static async Task UpsertRatesAsync(AppDbContext db, Dictionary<string, decimal> rates, CancellationToken cancellationToken)
    {
        if (rates.Count == 0) return;

        var currencies = await db.Currencies
            .Where(c => c.Code == "PHP" || rates.Keys.Contains(c.Code))
            .ToListAsync(cancellationToken);

        var phpId = currencies.FirstOrDefault(c => c.Code == "PHP")?.Id
            ?? throw new InvalidOperationException("PHP currency is not seeded.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        foreach (var (code, rate) in rates)
        {
            var currencyId = currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Id;
            if (currencyId is null) continue;

            var existing = await db.ExchangeRates.FirstOrDefaultAsync(
                er => er.FromCurrencyId == phpId && er.ToCurrencyId == currencyId && er.EffectiveDate == today,
                cancellationToken);

            if (existing is not null)
            {
                existing.Rate = rate;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.ExchangeRates.Add(new ExchangeRate
                {
                    Id = Guid.NewGuid(),
                    FromCurrencyId = phpId,
                    ToCurrencyId = currencyId.Value,
                    Rate = rate,
                    EffectiveDate = today,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static TimeSpan GetDelayUntilNextRun(DateTimeOffset now)
    {
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, 16, 5, 0, TimeSpan.Zero);
        if (next <= now)
            next = next.AddDays(1);

        return next - now;
    }
}
