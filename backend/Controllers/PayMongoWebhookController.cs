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
    ILogger<PayMongoWebhookController> logger) : ControllerBase
{
    private static readonly string[] PayableStatuses = ["sent", "viewed", "overdue"];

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

        var paymentAttributes = eventAttributes.GetProperty("data").GetProperty("attributes");

        if (!paymentAttributes.TryGetProperty("metadata", out var metadata) ||
            !metadata.TryGetProperty("invoice_id", out var invoiceIdProp) ||
            !Guid.TryParse(invoiceIdProp.GetString(), out var invoiceId))
        {
            logger.LogWarning("PayMongo payment.paid event is missing invoice_id metadata; nothing to update.");
            return Ok();
        }

        using var conn = (NpgsqlConnection)dapperContext.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        // Lock the row for the duration of the transaction so a concurrent retry
        // of the same webhook can't race this one into a double status-history insert.
        var oldStatus = await conn.ExecuteScalarAsync<string?>(
            new CommandDefinition(
                "SELECT status FROM invoices WHERE id = @Id FOR UPDATE",
                new { Id = invoiceId }, tx, cancellationToken: cancellationToken));

        if (oldStatus is null || !PayableStatuses.Contains(oldStatus))
        {
            // Invoice missing, already paid, or still a draft — treat as a no-op
            // so PayMongo's automatic retries stay idempotent.
            await tx.CommitAsync(cancellationToken);
            return Ok();
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE invoices
                SET status = 'paid', paid_at = NOW(), outstanding_balance = 0, updated_at = NOW()
                WHERE id = @Id
                """,
                new { Id = invoiceId }, tx, cancellationToken: cancellationToken));

        await InvoiceStatusHistoryRecorder.RecordAsync(conn, tx, invoiceId, oldStatus, "paid", null, cancellationToken);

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
