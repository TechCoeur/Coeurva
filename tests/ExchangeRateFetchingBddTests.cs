using System.Net;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Live Exchange Rate Fetching
///
///   Scenario: Rates refreshed daily at midnight
///     Given the background service runs at midnight PHT
///     When ExchangeRate-API is called successfully
///     Then rates for USD, SGD, AUD, EUR, GBP vs PHP are stored with a fresh timestamp
///
///   Scenario: Stale rate fallback on API failure
///     Given ExchangeRate-API returns an error
///     When the service runs
///     Then the previous rates are retained
///     And an error is logged: "Exchange rate fetch failed — using last known rates"
///
///   Scenario: Rate timestamp visible in settings
///     Given I am on Settings > Multi-Currency
///     Then I see current rates and the timestamp of the last successful fetch
///
/// The first two scenarios exercise ExchangeRateFetchService.FetchAndStoreRatesAsync
/// directly against Postgres, with a fake IHttpClientFactory standing in for
/// ExchangeRate-API. The "midnight PHT" schedule itself lives in
/// GetDelayUntilNextRun (a pure function of DateTimeOffset), not the DB-touching
/// method under test here, so these scenarios verify the actual upsert/fallback
/// behavior a run produces rather than the timer. The third scenario is covered
/// on the frontend — see frontend/src/test/CurrenciesSettingsBddTests.test.tsx —
/// since CurrencyController.GetRates (asserted here too) is what that page reads.
/// </summary>
public class ExchangeRateFetchingBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class FakeExchangeRateApiHandler(HttpStatusCode statusCode, string? body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode);
            if (body is not null)
                response.Content = new StringContent(body);
            return Task.FromResult(response);
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class NoopErrorLoggingService : IErrorLoggingService
    {
        public Task LogAsync(Guid? tenantId, string errorType, string source, string message, string? stackTrace, int? httpStatus, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class NoopBackgroundJobLogService : IBackgroundJobLogService
    {
        public Task<Guid> StartAsync(string jobType, CancellationToken cancellationToken = default) => Task.FromResult(Guid.NewGuid());
        public Task CompleteAsync(Guid logId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task FailAsync(Guid logId, string errorMessage, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>Captures every LogError call so tests can assert on the exact message text.</summary>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> ErrorMessages { get; } = [];

        IDisposable ILogger.BeginScope<TState>(TState state) => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                ErrorMessages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class StubTenantContext : ITenantContext
    {
        public Tenant? Tenant => null;
        public Guid? TenantId => null;
        public bool HasTenant => false;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static IServiceScopeFactory BuildScopeFactory()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ITenantContext, StubTenantContext>();
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(ConnectionString));
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["EXCHANGERATE_API_KEY"] = "test-key" })
            .Build();

    private static ExchangeRateFetchService BuildService(
        HttpMessageHandler handler, CapturingLogger<ExchangeRateFetchService> logger) =>
        new(
            new FakeHttpClientFactory(handler),
            BuildScopeFactory(),
            new NoopErrorLoggingService(),
            new NoopBackgroundJobLogService(),
            BuildConfiguration(),
            logger);

    // ExchangeRate-API's /latest/PHP returns "units of X per 1 PHP" — these are chosen so their
    // reciprocals (what UpsertRatesAsync actually stores: "PHP per 1 X") are exact decimals.
    private const string SuccessBody = """
        {
          "result": "success",
          "base_code": "PHP",
          "conversion_rates": {
            "PHP": 1,
            "USD": 0.02,
            "SGD": 0.025,
            "AUD": 0.04,
            "EUR": 0.016,
            "GBP": 0.01
          }
        }
        """;

    /// <summary>Directly upserts a known USD→PHP rate dated yesterday, standing in for "rates already on file".</summary>
    private static async Task<Guid> SeedYesterdaysUsdRateAsync(NpgsqlConnection conn, decimal phpPerUsd)
    {
        var phpId = await conn.QuerySingleCurrencyIdAsync("PHP");
        var usdId = await conn.QuerySingleCurrencyIdAsync("USD");

        var id = Guid.NewGuid();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO exchange_rates (id, from_currency_id, to_currency_id, rate, effective_date, created_at, updated_at)
            VALUES (@id, @usdId, @phpId, @rate, (CURRENT_DATE - INTERVAL '1 day')::date, now() - INTERVAL '1 day', now() - INTERVAL '1 day')
            ON CONFLICT (from_currency_id, to_currency_id, effective_date) DO UPDATE SET rate = @rate
            """, conn);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("phpId", phpId);
        cmd.Parameters.AddWithValue("usdId", usdId);
        cmd.Parameters.AddWithValue("rate", phpPerUsd);
        await cmd.ExecuteNonQueryAsync();

        return id;
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, params Guid[] exchangeRateIds)
    {
        foreach (var id in exchangeRateIds)
            await using (var cmd = new NpgsqlCommand("DELETE FROM exchange_rates WHERE id = @id", conn))
            {
                cmd.Parameters.AddWithValue("id", id);
                await cmd.ExecuteNonQueryAsync();
            }
    }

    /// <summary>Snapshots today's X→PHP rows before a test overwrites them (this runs against the
    /// shared database real traffic uses, so today's row may be a live rate the actual daily job
    /// already stored). Restore afterward instead of deleting, to avoid destroying real data.</summary>
    private static async Task<Dictionary<string, (Guid Id, decimal Rate, DateTime UpdatedAt)>> SnapshotTodaysRatesAsync(
        NpgsqlConnection conn, params string[] codes)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var snapshot = new Dictionary<string, (Guid, decimal, DateTime)>();

        foreach (var code in codes)
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT er.id, er.rate, er.updated_at
                FROM exchange_rates er
                JOIN currencies target ON target.id = er.from_currency_id AND target.code = @code
                JOIN currencies php ON php.id = er.to_currency_id AND php.code = 'PHP'
                WHERE er.effective_date = @today
                """, conn);
            cmd.Parameters.AddWithValue("code", code);
            cmd.Parameters.AddWithValue("today", today);

            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                snapshot[code] = (reader.GetGuid(0), reader.GetDecimal(1), reader.GetDateTime(2));
        }

        return snapshot;
    }

    /// <summary>Restores exactly what SnapshotTodaysRatesAsync captured: rows that pre-existed are
    /// reset to their original values, rows the test created from scratch are deleted.</summary>
    private static async Task RestoreTodaysRatesAsync(
        NpgsqlConnection conn, Dictionary<string, (Guid Id, decimal Rate, DateTime UpdatedAt)> snapshot, params string[] codes)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        foreach (var code in codes)
        {
            if (snapshot.TryGetValue(code, out var original))
            {
                await using var cmd = new NpgsqlCommand(
                    "UPDATE exchange_rates SET rate = @rate, updated_at = @updatedAt WHERE id = @id", conn);
                cmd.Parameters.AddWithValue("id", original.Id);
                cmd.Parameters.AddWithValue("rate", original.Rate);
                cmd.Parameters.AddWithValue("updatedAt", original.UpdatedAt);
                await cmd.ExecuteNonQueryAsync();
            }
            else
            {
                await using var cmd = new NpgsqlCommand(
                    """
                    DELETE FROM exchange_rates er
                    USING currencies target, currencies php
                    WHERE er.from_currency_id = target.id AND target.code = @code
                      AND er.to_currency_id = php.id AND php.code = 'PHP'
                      AND er.effective_date = @today
                    """, conn);
                cmd.Parameters.AddWithValue("code", code);
                cmd.Parameters.AddWithValue("today", today);
                await cmd.ExecuteNonQueryAsync();
            }
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Rates refreshed daily at midnight
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_SuccessfulFetch_StoresFreshRatesForAllFiveCurrencies()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: ExchangeRate-API responds successfully
        var handler = new FakeExchangeRateApiHandler(HttpStatusCode.OK, SuccessBody);
        var logger = new CapturingLogger<ExchangeRateFetchService>();
        var service = BuildService(handler, logger);

        var before = DateTime.UtcNow;
        var targetCodes = new[] { "USD", "SGD", "AUD", "EUR", "GBP" };
        var snapshot = await SnapshotTodaysRatesAsync(conn, targetCodes);

        try
        {
            // When: the service runs
            await service.FetchAndStoreRatesAsync(CancellationToken.None);

            // Then: rates for USD, SGD, AUD, EUR, GBP vs PHP are stored with a fresh timestamp
            // (stored as "PHP per 1 X" — the reciprocal of the API's "X per 1 PHP" response)
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var phpId = await conn.QuerySingleCurrencyIdAsync("PHP");

            foreach (var (code, expectedRate) in new (string, decimal)[]
                     {
                         ("USD", 50m), ("SGD", 40m), ("AUD", 25m), ("EUR", 62.5m), ("GBP", 100m)
                     })
            {
                var currencyId = await conn.QuerySingleCurrencyIdAsync(code);

                await using var cmd = new NpgsqlCommand(
                    """
                    SELECT rate, updated_at FROM exchange_rates
                    WHERE from_currency_id = @currencyId AND to_currency_id = @phpId AND effective_date = @today
                    """, conn);
                cmd.Parameters.AddWithValue("phpId", phpId);
                cmd.Parameters.AddWithValue("currencyId", currencyId);
                cmd.Parameters.AddWithValue("today", today);

                await using var reader = await cmd.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync(), $"Expected a {code} rate row for today.");
                Assert.Equal(expectedRate, reader.GetDecimal(0));
                Assert.True(reader.GetDateTime(1) >= before, $"{code} rate's updated_at should be fresh.");
            }
        }
        finally
        {
            await RestoreTodaysRatesAsync(conn, snapshot, targetCodes);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Stale rate fallback on API failure
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_ApiFailure_RetainsPreviousRatesAndLogsExpectedMessage()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: a previously known USD rate is on file, and ExchangeRate-API is down
        var seededRateId = await SeedYesterdaysUsdRateAsync(conn, 58.50m);
        var handler = new FakeExchangeRateApiHandler(HttpStatusCode.InternalServerError, null);
        var logger = new CapturingLogger<ExchangeRateFetchService>();
        var service = BuildService(handler, logger);

        try
        {
            // When: the service runs
            await Assert.ThrowsAnyAsync<Exception>(() => service.FetchAndStoreRatesAsync(CancellationToken.None));

            // Then: the previous rate is retained, untouched
            await using var cmd = new NpgsqlCommand("SELECT rate FROM exchange_rates WHERE id = @id", conn);
            cmd.Parameters.AddWithValue("id", seededRateId);
            var rate = (decimal)(await cmd.ExecuteScalarAsync())!;
            Assert.Equal(58.50m, rate);

            // And: an error is logged with the expected message
            Assert.Contains("Exchange rate fetch failed — using last known rates", logger.ErrorMessages);
        }
        finally
        {
            await CleanupAsync(conn, seededRateId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario: Rate timestamp visible in settings
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_GetRates_ReturnsCurrentRatesAndLastSuccessfulFetchTimestamp()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // Given: the daily job has successfully stored today's rates
        var handler = new FakeExchangeRateApiHandler(HttpStatusCode.OK, SuccessBody);
        var logger = new CapturingLogger<ExchangeRateFetchService>();
        var service = BuildService(handler, logger);

        var targetCodes = new[] { "USD", "SGD", "AUD", "EUR", "GBP" };
        var snapshot = await SnapshotTodaysRatesAsync(conn, targetCodes);

        try
        {
            await service.FetchAndStoreRatesAsync(CancellationToken.None);

            // When: Settings > Multi-Currency reads the current rates (CurrencyController.GetRates
            // is what the frontend calls — see CurrenciesSettingsPage / apiClient.get('/api/currency/rates'))
            var currencyService = new CurrencyService(BuildDapperContext());
            var rates = await currencyService.GetLatestRatesAsync();
            var lastUpdated = await currencyService.GetRateLastUpdatedAsync();

            // Then: current rates and the timestamp of the last successful fetch are both available
            Assert.Equal(50m, rates["USD"]);
            Assert.NotNull(lastUpdated);
            Assert.True(lastUpdated!.Value >= DateTime.UtcNow.AddMinutes(-1));
        }
        finally
        {
            await RestoreTodaysRatesAsync(conn, snapshot, targetCodes);
        }
    }

    private static Infrastructure.DapperContext BuildDapperContext() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build());
}

internal static class NpgsqlConnectionExtensions
{
    public static async Task<Guid> QuerySingleCurrencyIdAsync(this NpgsqlConnection conn, string code)
    {
        await using var cmd = new NpgsqlCommand("SELECT id FROM currencies WHERE code = @code", conn);
        cmd.Parameters.AddWithValue("code", code);
        var result = await cmd.ExecuteScalarAsync();
        return result is Guid id ? id : throw new InvalidOperationException($"Currency {code} is not seeded.");
    }
}
