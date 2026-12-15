using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Coeurva.Api.Infrastructure;

public enum IdempotencyClaimOutcome { Claimed, InFlight, Mismatch, Replay }

public sealed record IdempotencyClaim(IdempotencyClaimOutcome Outcome, int? ResponseStatus = null, string? ResponseBody = null);

/// <summary>Persistence for Idempotency-Key records (CRVA-87). Scoped per (tenant, key, endpoint).</summary>
public interface IIdempotencyStore
{
    /// <summary>Atomically claims the key, or reports why it can't be (replay of a finished request, in-flight duplicate, key reused with a different payload).</summary>
    Task<IdempotencyClaim> TryClaimAsync(Guid tenantId, string key, string endpoint, string requestHash, CancellationToken ct);
    Task CompleteAsync(Guid tenantId, string key, string endpoint, int responseStatus, string? responseBody, CancellationToken ct);
    /// <summary>Drops an unfinished claim (the request failed) so the client can retry with the same key.</summary>
    Task ReleaseAsync(Guid tenantId, string key, string endpoint, CancellationToken ct);
}

internal sealed record StoredKey(string RequestHash, int? ResponseStatus, string? ResponseBody);

public sealed class IdempotencyStore(DapperContext dapperContext) : IIdempotencyStore
{
    // An unfinished claim older than this is treated as abandoned (the worker crashed) and may be re-claimed.
    private const string StaleAfter = "2 minutes";

    public async Task<IdempotencyClaim> TryClaimAsync(Guid tenantId, string key, string endpoint, string requestHash, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();

        // A concurrent failure can delete the row between our insert and select; a few attempts cover that.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var claimed = await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
                $"""
                INSERT INTO idempotency_keys (tenant_id, "key", endpoint, request_hash, created_at)
                VALUES (@TenantId, @Key, @Endpoint, @Hash, NOW())
                ON CONFLICT (tenant_id, "key", endpoint) DO UPDATE SET created_at = NOW()
                WHERE idempotency_keys.response_status IS NULL
                  AND idempotency_keys.request_hash = EXCLUDED.request_hash
                  AND idempotency_keys.created_at < NOW() - INTERVAL '{StaleAfter}'
                RETURNING 1
                """,
                new { TenantId = tenantId, Key = key, Endpoint = endpoint, Hash = requestHash }, cancellationToken: ct));
            if (claimed is not null)
                return new IdempotencyClaim(IdempotencyClaimOutcome.Claimed);

            var existing = await conn.QuerySingleOrDefaultAsync<StoredKey>(new CommandDefinition(
                """
                SELECT request_hash AS RequestHash, response_status AS ResponseStatus, response_body AS ResponseBody
                FROM idempotency_keys
                WHERE tenant_id = @TenantId AND "key" = @Key AND endpoint = @Endpoint
                """,
                new { TenantId = tenantId, Key = key, Endpoint = endpoint }, cancellationToken: ct));
            if (existing is null) continue;

            if (existing.RequestHash != requestHash)
                return new IdempotencyClaim(IdempotencyClaimOutcome.Mismatch);
            return existing.ResponseStatus is { } status
                ? new IdempotencyClaim(IdempotencyClaimOutcome.Replay, status, existing.ResponseBody)
                : new IdempotencyClaim(IdempotencyClaimOutcome.InFlight);
        }

        return new IdempotencyClaim(IdempotencyClaimOutcome.InFlight);
    }

    public async Task CompleteAsync(Guid tenantId, string key, string endpoint, int responseStatus, string? responseBody, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE idempotency_keys SET response_status = @Status, response_body = @Body
            WHERE tenant_id = @TenantId AND "key" = @Key AND endpoint = @Endpoint
            """,
            new { TenantId = tenantId, Key = key, Endpoint = endpoint, Status = responseStatus, Body = responseBody }, cancellationToken: ct));
    }

    public async Task ReleaseAsync(Guid tenantId, string key, string endpoint, CancellationToken ct)
    {
        using var conn = dapperContext.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM idempotency_keys
            WHERE tenant_id = @TenantId AND "key" = @Key AND endpoint = @Endpoint AND response_status IS NULL
            """,
            new { TenantId = tenantId, Key = key, Endpoint = endpoint }, cancellationToken: ct));
    }
}

/// <summary>
/// Opt-in <c>Idempotency-Key</c> support for create endpoints (CRVA-87). Requests without the header behave as before.
/// Same key + same payload → the stored response is replayed (no second record). Same key + different payload → 422.
/// Same key while the first request is still running → 409.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class IdempotentAttribute() : ServiceFilterAttribute(typeof(IdempotencyFilter));

public sealed class IdempotencyFilter(
    IIdempotencyStore store,
    ITenantContext tenantContext,
    IOptions<JsonOptions> jsonOptions) : IAsyncActionFilter
{
    public const string HeaderName = "Idempotency-Key";
    private const int MaxKeyLength = 255;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.Headers.TryGetValue(HeaderName, out var header) || string.IsNullOrWhiteSpace(header.ToString())
            || tenantContext.TenantId is not { } tenantId)
        {
            await next();
            return;
        }

        var key = header.ToString().Trim();
        if (key.Length > MaxKeyLength)
        {
            context.Result = new BadRequestObjectResult(new { error = $"{HeaderName} must be at most {MaxKeyLength} characters." });
            return;
        }

        var endpoint = $"{request.Method} {context.ActionDescriptor.AttributeRouteInfo?.Template ?? request.Path.Value}";
        var hash = HashRequest(context);
        var ct = context.HttpContext.RequestAborted;

        var claim = await store.TryClaimAsync(tenantId, key, endpoint, hash, ct);
        switch (claim.Outcome)
        {
            case IdempotencyClaimOutcome.Mismatch:
                context.Result = new ObjectResult(new { error = $"{HeaderName} was already used with a different request payload." }) { StatusCode = StatusCodes.Status422UnprocessableEntity };
                return;
            case IdempotencyClaimOutcome.InFlight:
                context.Result = new ObjectResult(new { error = "A request with this Idempotency-Key is still being processed." }) { StatusCode = StatusCodes.Status409Conflict };
                return;
            case IdempotencyClaimOutcome.Replay:
                context.HttpContext.Response.Headers["Idempotent-Replayed"] = "true";
                context.Result = claim.ResponseBody is null
                    ? new StatusCodeResult(claim.ResponseStatus!.Value)
                    : new ContentResult { StatusCode = claim.ResponseStatus, Content = claim.ResponseBody, ContentType = "application/json" };
                return;
        }

        ActionExecutedContext executed;
        try
        {
            executed = await next();
        }
        catch
        {
            await store.ReleaseAsync(tenantId, key, endpoint, CancellationToken.None);
            throw;
        }

        var (status, body, success) = Describe(executed);
        if (executed.Exception is null && success)
            await store.CompleteAsync(tenantId, key, endpoint, status, body, CancellationToken.None);
        else
            await store.ReleaseAsync(tenantId, key, endpoint, CancellationToken.None); // failed requests may be retried with the same key
    }

    private (int Status, string? Body, bool Success) Describe(ActionExecutedContext executed)
    {
        switch (executed.Result)
        {
            case ObjectResult { StatusCode: var code } obj:
                var status = code ?? StatusCodes.Status200OK;
                return (status, obj.Value is null ? null : JsonSerializer.Serialize(obj.Value, jsonOptions.Value.JsonSerializerOptions), status is >= 200 and < 300);
            case IStatusCodeActionResult { StatusCode: { } sc }:
                return (sc, null, sc is >= 200 and < 300);
            default:
                return (0, null, false);
        }
    }

    private string HashRequest(ActionExecutingContext context)
    {
        var args = context.ActionArguments
            .Where(a => a.Value is not CancellationToken)
            .OrderBy(a => a.Key, StringComparer.Ordinal)
            .ToDictionary(a => a.Key, a => a.Value);
        var json = JsonSerializer.Serialize(args, jsonOptions.Value.JsonSerializerOptions);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
