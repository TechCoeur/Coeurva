using System.Security.Claims;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

/// <summary>
/// CRVA-98 AI Analysis. Data flow: browser → this API (tenant from ITenantContext only) → AiToolbox (read-only, allow-listed, tenant-scoped)
/// → Anthropic. The API key lives only in server configuration. Roles (OQ-105-3 default): Owner + Accountant; consent is Owner-only.
/// </summary>
[ApiController]
[Route("api/ai")]
[Authorize(Policy = Policies.AccountantOrAbove)]
public class AiController(
    AiAssistant assistant,
    IAiStateStore store,
    ITenantContext tenantContext,
    IAuditService auditService) : ControllerBase
{
    private Guid? UserId =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;

    [HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        var availability = await assistant.CheckAsync(tenantId, UserId);
        var state = await store.GetStateAsync(tenantId);
        return Ok(new
        {
            available = availability == AiAvailability.Available,
            code = AiGate.Code(availability),
            message = AiGate.Message(availability),
            consentGiven = state.ConsentAt is not null,
            disclaimer = AiAssistant.Disclaimer,
        });
    }

    [HttpPost("consent")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> Consent([FromBody] ConsentRequest request)
    {
        if (tenantContext.TenantId is not { } tenantId || UserId is not { } userId) return Unauthorized();
        await store.SetConsentAsync(tenantId, userId, request.Granted);
        await auditService.LogAsync(new AuditEntry(request.Granted ? "ai.consent_granted" : "ai.consent_revoked", "AiSettings", tenantId));
        return NoContent();
    }

    [HttpPost("ask")]
    public async Task Ask([FromBody] AskRequest request, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not { } tenantId) { Response.StatusCode = 401; return; }
        var userId = UserId;

        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 1000)
        {
            await WriteJsonAsync(422, new { code = "invalid_question", message = "Ask a question of up to 1,000 characters." });
            return;
        }

        // Gate BEFORE any provider call (AC-105-2/6/8/9).
        var availability = await assistant.CheckAsync(tenantId, userId);
        if (availability != AiAvailability.Available)
        {
            var status = availability switch
            {
                AiAvailability.RateLimited or AiAvailability.BudgetExceeded => 429,
                AiAvailability.NotConfigured => 503,
                _ => 403,
            };
            await WriteJsonAsync(status, new { code = AiGate.Code(availability), message = AiGate.Message(availability) });
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        async Task Emit(string name, object data)
        {
            await Response.WriteAsync($"event: {name}\ndata: {JsonSerializer.Serialize(data, JsonOpts)}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        await Emit("status", new { state = "thinking" });
        var answer = await assistant.AskAsync(tenantId, userId, request.Question.Trim(), tenantContext.Tenant?.Timezone ?? "Asia/Manila", Emit, cancellationToken);

        await auditService.LogAsync(new AuditEntry("ai.question_asked", "AiUsage", answer.UsageId, AfterSnapshot: new { answer.Outcome }), cancellationToken);

        if (answer.Text is null)
        {
            await Emit("error", new
            {
                code = answer.Outcome,
                retryable = answer.Outcome is "timeout" or "provider_error" or "provider_rate_limited" or "no_answer" or "max_turns",
                message = "I couldn't complete that right now. Please try again.",
            });
            return;
        }

        foreach (var chunk in Chunk(answer.Text, 80))
            await Emit("delta", new { text = chunk });
        await Emit("done", new { usageId = answer.UsageId, citations = answer.Citations, disclaimer = AiAssistant.Disclaimer });
    }

    [HttpPost("feedback")]
    public async Task<IActionResult> Feedback([FromBody] FeedbackRequest request)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        if (request.Rating is not (-1 or 1)) return UnprocessableEntity(new { error = "Rating must be 1 or -1." });
        var comment = request.Comment is { Length: > 500 } c ? c[..500] : request.Comment;
        await store.InsertFeedbackAsync(tenantId, UserId, request.UsageId, request.Rating, comment);
        return NoContent();
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private async Task WriteJsonAsync(int status, object body)
    {
        Response.StatusCode = status;
        Response.ContentType = "application/json";
        await Response.WriteAsync(JsonSerializer.Serialize(body, JsonOpts));
    }

    private static IEnumerable<string> Chunk(string s, int size)
    {
        for (var i = 0; i < s.Length; i += size) yield return s.Substring(i, Math.Min(size, s.Length - i));
    }
}

public record AskRequest(string Question);
public record ConsentRequest(bool Granted);
public record FeedbackRequest(Guid UsageId, int Rating, string? Comment);
