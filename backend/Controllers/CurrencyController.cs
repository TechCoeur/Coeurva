using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/currency")]
[Authorize]
public class CurrencyController(ICurrencyService currencyService) : ControllerBase
{
    [HttpGet("rates")]
    public async Task<IActionResult> GetRates(CancellationToken cancellationToken = default)
    {
        var rates = await currencyService.GetLatestRatesAsync();
        return Ok(rates);
    }
}
