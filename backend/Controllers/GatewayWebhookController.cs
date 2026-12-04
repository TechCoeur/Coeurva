using System.Text;
using Coeurva.Api.Services.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>
/// Webhook for any registered gateway: POST /api/webhooks/{provider}/{tenantId}.
/// The webhook is a *trigger*: we look up our own payment attempt, then ask the gateway for the real
/// state using that business's credentials. Forged bodies can at most cause one status lookup.
/// </summary>
[ApiController]
[Route("api/webhooks/{provider}/{tenantId:guid}")]
[AllowAnonymous]
public class GatewayWebhookController(
    IPaymentProviderRegistry registry,
    IGatewayCredentialStore credentialStore,
    IPaymentConfirmationService confirmation,
    ILogger<GatewayWebhookController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(string provider, Guid tenantId, CancellationToken cancellationToken)
    {
        var gateway = registry.Find(provider);
        if (gateway is null) return NotFound();

        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true))
            rawBody = await reader.ReadToEndAsync(cancellationToken);

        var config = await credentialStore.GetAsync(tenantId, gateway.Key, cancellationToken);
        if (config?.Credentials is null) return Ok(); // nothing to confirm against; don't leak tenant existence

        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        if (gateway.VerifyWebhook(config.Credentials, rawBody, headers) == WebhookSignature.Invalid)
        {
            logger.LogWarning("{Provider} webhook rejected: invalid signature (tenant {TenantId}).", provider, tenantId);
            return Unauthorized();
        }

        var attempt = await confirmation.FindAttemptAsync(
            tenantId, gateway.Key, gateway.ExtractReferences(rawBody, Request.ContentType), cancellationToken);
        if (attempt is null)
        {
            logger.LogInformation("{Provider} webhook for tenant {TenantId} matched no payment attempt.", provider, tenantId);
            return Ok();
        }

        try
        {
            await confirmation.ConfirmAsync(attempt, cancellationToken);
        }
        catch (PaymentProviderException ex)
        {
            // Gateway unreachable: ask for a retry rather than losing the payment.
            logger.LogError(ex, "{Provider} status lookup failed for attempt {AttemptId}.", provider, attempt.Id);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Ok();
    }
}
