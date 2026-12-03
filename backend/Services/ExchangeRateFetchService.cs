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
    IErrorLoggingService errorLoggingService,
    IBackgroundJobLogService backgroundJobLogService,
    IConfiguration configuration,
    ILogger<ExchangeRateFetchService> logger) : BackgroundService
{
    private static readonly string[] TargetCurrencyCodes = ["USD", "SGD", "AUD", "EUR", "GBP"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Don't wait a full day on a fresh deploy / missed run: fetch now if today's rates are missing.
        try
        {
            if (!await HasRatesForTodayAsync(stoppingToken))
                await FetchAndStoreRatesAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch
        {
            // Already logged inside FetchAndStoreRatesAsync; the daily schedule will retry.
        }

        await Task.Delay(GetDelayUntilNextRun(DateTimeOffset.UtcNow), stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await FetchAndStoreRatesAsync(stoppingToken);
            }
            catch
            {
                // Already logged (ILogger + IErrorLoggingService) inside FetchAndStoreRatesAsync —
                // swallow here so the daily timer keeps running on the next tick.
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs one fetch-and-upsert cycle immediately. Used by the daily timer and by the manual refresh endpoint.
    /// On failure, existing rates are left untouched (the API call is fetched and validated before any DB write).</summary>
    public async Task FetchAndStoreRatesAsync(CancellationToken cancellationToken)
    {
        var jobLogId = await backgroundJobLogService.StartAsync(nameof(ExchangeRateFetchService), cancellationToken);

        try
        {
            var rates = await FetchRatesFromApiAsync(cancellationToken);

            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await UpsertRatesAsync(db, rates, cancellationToken);

            await backgroundJobLogService.CompleteAsync(jobLogId, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exchange rate fetch failed — using last known rates");
            await backgroundJobLogService.FailAsync(jobLogId, ex.Message, cancellationToken);
            await errorLoggingService.LogAsync(null, ex.GetType().Name, nameof(ExchangeRateFetchService), ex.Message, ex.StackTrace, null, cancellationToken);
            throw;
        }
    }

    private async Task<bool> HasRatesForTodayAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await db.ExchangeRates.AnyAsync(er => er.EffectiveDate == today, cancellationToken);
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

        if (doc.RootElement.TryGetProperty("result", out var result) && result.GetString() != "success")
        {
            var errorType = doc.RootElement.TryGetProperty("error-type", out var et) ? et.GetString() : "unknown";
            throw new InvalidOperationException($"ExchangeRate-API returned an error result: {errorType}");
        }

        var conversionRates = doc.RootElement.GetProperty("conversion_rates");

        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in TargetCurrencyCodes)
        {
            if (conversionRates.TryGetProperty(code, out var rateElement)
                && rateElement.TryGetDecimal(out var rate) && rate > 0)
                rates[code] = rate;
        }

        return rates;
    }

    /// <summary>
    /// ExchangeRate-API's /latest/PHP endpoint returns "units of X per 1 PHP" (e.g. USD: 0.017).
    /// CurrencyService.GetLatestRatesAsync — and every other exchange_rates row in this codebase,
    /// e.g. the invoice FX rate seeded in ForeignCurrencyInvoiceBddTests — stores and reads rows
    /// the other way round: from_currency = X, to_currency = PHP, rate = "PHP per 1 X" (e.g. USD:
    /// ~58.50). Each fetched rate is inverted here so it lands in that same direction.
    /// </summary>
    private static async Task UpsertRatesAsync(AppDbContext db, Dictionary<string, decimal> ratesPerPhp, CancellationToken cancellationToken)
    {
        if (ratesPerPhp.Count == 0) return;

        var currencies = await db.Currencies
            .Where(c => c.Code == "PHP" || ratesPerPhp.Keys.Contains(c.Code))
            .ToListAsync(cancellationToken);

        var phpId = currencies.FirstOrDefault(c => c.Code == "PHP")?.Id
            ?? throw new InvalidOperationException("PHP currency is not seeded.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        foreach (var (code, ratePerPhp) in ratesPerPhp)
        {
            var currencyId = currencies.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Id;
            if (currencyId is null) continue;

            var phpPerUnit = 1m / ratePerPhp;

            var existing = await db.ExchangeRates.FirstOrDefaultAsync(
                er => er.FromCurrencyId == currencyId && er.ToCurrencyId == phpId && er.EffectiveDate == today,
                cancellationToken);

            if (existing is not null)
            {
                existing.Rate = phpPerUnit;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.ExchangeRates.Add(new ExchangeRate
                {
                    Id = Guid.NewGuid(),
                    FromCurrencyId = currencyId.Value,
                    ToCurrencyId = phpId,
                    Rate = phpPerUnit,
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
