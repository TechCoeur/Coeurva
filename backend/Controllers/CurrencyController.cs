using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/currency")]
[Authorize]
public class CurrencyController(ICurrencyService currencyService, ExchangeRateFetchService exchangeRateFetchService) : ControllerBase
{
    [HttpGet("rates")]
    public async Task<IActionResult> GetRates(CancellationToken cancellationToken = default)
    {
        var rates = await currencyService.GetLatestRatesAsync();
        var lastUpdated = await currencyService.GetRateLastUpdatedAsync();
        return Ok(new { rates, lastUpdated });
    }

    [HttpPost("rates/refresh")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> RefreshRates(CancellationToken cancellationToken = default)
    {
        await exchangeRateFetchService.FetchAndStoreRatesAsync(cancellationToken);

        var rates = await currencyService.GetLatestRatesAsync();
        var lastUpdated = await currencyService.GetRateLastUpdatedAsync();
        return Ok(new { rates, lastUpdated });
    }
}
