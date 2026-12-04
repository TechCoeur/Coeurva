using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Controllers;

/// <summary>
/// Receives PayMongo webhook events. Public by necessity (PayMongo calls this
/// directly, with no Supabase session) — trust is established purely through
/// HMAC signature verification, not auth middleware.
/// </summary>
[ApiController]
[Route("api/webhooks/paymongo")]
[AllowAnonymous]
public class PayMongoWebhookController(
    IConfiguration configuration,
    DapperContext dapperContext,
    IPaymentRecorder paymentRecorder,
    ILogger<PayMongoWebhookController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        Request.EnableBuffering();
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(cancellationToken);
        }
        Request.Body.Position = 0;

        var secret = configuration["PAYMONGO_WEBHOOK_SECRET"];
        if (string.IsNullOrEmpty(secret))
        {
            logger.LogError("PAYMONGO_WEBHOOK_SECRET is not configured; rejecting webhook.");
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (!Request.Headers.TryGetValue("Paymongo-Signature", out var signatureHeader) ||
            !IsValidSignature(rawBody, signatureHeader.ToString(), secret))
        {
            logger.LogWarning("PayMongo webhook rejected: missing or invalid signature.");
            return Unauthorized();
        }

        using var json = JsonDocument.Parse(rawBody);
        var eventAttributes = json.RootElement.GetProperty("data").GetProperty("attributes");
        var eventType = eventAttributes.GetProperty("type").GetString();

        // Only a confirmed payment moves an invoice to Paid — every other event
        // (payment.failed, source.chargeable, etc.) is acknowledged and ignored.
        if (eventType != "payment.paid")
            return Ok();

        var paymentData = eventAttributes.GetProperty("data");
        var paymentAttributes = paymentData.GetProperty("attributes");

        // Accept both "invoiceId" (checkout metadata we set) and legacy "invoice_id".
        string? invoiceIdRaw = null;
        if (paymentAttributes.TryGetProperty("metadata", out var metadata))
        {
            if (metadata.TryGetProperty("invoiceId", out var camel)) invoiceIdRaw = camel.GetString();
            else if (metadata.TryGetProperty("invoice_id", out var snake)) invoiceIdRaw = snake.GetString();
        }

        if (!Guid.TryParse(invoiceIdRaw, out var invoiceId))
        {
            logger.LogWarning("PayMongo payment.paid event is missing invoiceId metadata; nothing to update.");
            return Ok();
        }

        var paymongoPaymentId = paymentData.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        // PayMongo amounts are centavos.
        var amount = paymentAttributes.TryGetProperty("amount", out var amountProp) ? amountProp.GetInt64() / 100m : 0m;
        var method = paymentAttributes.TryGetProperty("source", out var source) && source.TryGetProperty("type", out var type)
            ? type.GetString() ?? "online"
            : "online";

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var result = await paymentRecorder.RecordAsync(
            tx,
            new RecordPaymentCommand(
                invoiceId, amount, "online", method, DateTimeOffset.UtcNow,
                ReferenceNumber: paymongoPaymentId, Provider: "paymongo", ProviderPaymentId: paymongoPaymentId),
            cancellationToken);

        if (result.Outcome != RecordPaymentOutcome.Recorded)
        {
            // Duplicate delivery, missing/already-paid/draft invoice, or an amount that no longer fits:
            // acknowledge with 200 so PayMongo's automatic retries stop, and leave the books untouched.
            logger.LogInformation(
                "PayMongo webhook for invoice {InvoiceId} not applied: {Outcome} {Error}", invoiceId, result.Outcome, result.Error);
            await tx.RollbackAsync(cancellationToken);
            return Ok();
        }

        await tx.CommitAsync(cancellationToken);
        return Ok();
    }

    /// <summary>
    /// PayMongo signs webhooks as "Paymongo-Signature: t={timestamp},te={test_sig},li={live_sig}"
    /// where each signature is HMAC-SHA256("{timestamp}.{rawBody}", webhookSecret) hex-encoded.
    /// We accept either the test or live component matching our configured secret.
    /// </summary>
    private static bool IsValidSignature(string rawBody, string signatureHeader, string secret)
    {
        string? timestamp = null;
        string? testSignature = null;
        string? liveSignature = null;

        foreach (var part in signatureHeader.Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;

            switch (kv[0].Trim())
            {
                case "t": timestamp = kv[1].Trim(); break;
                case "te": testSignature = kv[1].Trim(); break;
                case "li": liveSignature = kv[1].Trim(); break;
            }
        }

        if (timestamp is null || (testSignature is null && liveSignature is null))
            return false;

        var signedPayload = $"{timestamp}.{rawBody}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(signedPayload)));

        return (testSignature is not null && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(testSignature)))
            || (liveSignature is not null && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(liveSignature)));
    }
}
