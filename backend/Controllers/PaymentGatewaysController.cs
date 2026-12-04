using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>A business connects its own gateway account(s). Secrets are write-only: never returned.</summary>
[ApiController]
[Route("api/settings/payment-gateways")]
[Authorize(Policy = Policies.OwnerOnly)]
public class PaymentGatewaysController(
    IPaymentProviderRegistry registry,
    IGatewayCredentialStore store,
    IAuditService auditService,
    ITenantContext tenantContext,
    IConfiguration configuration) : ControllerBase
{
    public sealed record SaveGatewayRequest(string ApiKey, string? Salt, bool Sandbox, bool Enabled = true);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var configs = (await store.ListAsync(tenantId, cancellationToken)).ToDictionary(c => c.Provider);

        return Ok(registry.All.Select(p =>
        {
            configs.TryGetValue(p.Key, out var c);
            return new
            {
                provider = p.Key,
                displayName = p.DisplayName,
                connected = c?.Credentials is not null,
                enabled = c?.IsEnabled ?? false,
                sandbox = c?.Sandbox ?? false,
                apiKeyLast4 = c?.ApiKeyLast4,
                apiKeyLabel = p.UiHints.ApiKeyLabel,
                secretLabel = p.UiHints.SecretLabel,
                supportsSandboxToggle = p.UiHints.SupportsSandboxToggle,
                // Only gateways that can't take a per-request webhook need the business to register this URL.
                webhookSetupNote = p.UiHints.WebhookSetupNote,
                webhookUrl = p.UiHints.WebhookSetupNote is null
                    ? null
                    : $"{(configuration["API_PUBLIC_URL"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/')}/api/webhooks/{p.Key}/{tenantId}",
            };
        }));
    }

    [HttpPut("{provider}")]
    public async Task<IActionResult> Save(string provider, [FromBody] SaveGatewayRequest request, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var gateway = registry.Find(provider);
        if (gateway is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.ApiKey)) return BadRequest(new { error = "API key is required." });

        await store.SaveAsync(tenantId, gateway.Key,
            new GatewayCredentials(request.ApiKey.Trim(), string.IsNullOrWhiteSpace(request.Salt) ? null : request.Salt.Trim(), request.Sandbox),
            request.Enabled, cancellationToken);

        // Never put secrets in the audit trail.
        await auditService.LogAsync(new AuditEntry(
            Action: "payment_gateway.connected", EntityType: "PaymentGateway", EntityId: tenantId,
            AfterSnapshot: new { provider = gateway.Key, request.Sandbox, request.Enabled }), cancellationToken);
        return NoContent();
    }

    [HttpDelete("{provider}")]
    public async Task<IActionResult> Disconnect(string provider, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var gateway = registry.Find(provider);
        if (gateway is null) return NotFound();

        await store.DisconnectAsync(tenantId, gateway.Key, cancellationToken);
        await auditService.LogAsync(new AuditEntry(
            Action: "payment_gateway.disconnected", EntityType: "PaymentGateway", EntityId: tenantId,
            AfterSnapshot: new { provider = gateway.Key }), cancellationToken);
        return NoContent();
    }
}
