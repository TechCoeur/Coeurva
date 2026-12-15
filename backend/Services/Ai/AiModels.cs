using System.Text.Json;

namespace Coeurva.Api.Services.Ai;

// ── Provider-neutral conversation model (the only types the orchestrator and tests touch) ──────────

public abstract record AiBlock;
/// <summary>Raw = the provider's JSON for this block, echoed back verbatim on the next turn (required for thinking blocks).</summary>
public record AiText(string Text, JsonElement? Raw = null) : AiBlock;
public record AiToolUse(string Id, string Name, JsonElement Input, JsonElement? Raw = null) : AiBlock;
public record AiToolResult(string ToolUseId, string Content, bool IsError = false) : AiBlock;
public record AiOpaque(JsonElement Raw) : AiBlock;

public record AiMessage(string Role, List<AiBlock> Blocks)
{
    public static AiMessage User(string text) => new("user", [new AiText(text)]);
}

public record AiToolDef(string Name, string Description, Dictionary<string, object> Properties, string[] Required);

public record AiRequest(string Model, string System, IReadOnlyList<AiMessage> Messages, IReadOnlyList<AiToolDef> Tools, int MaxTokens);

public record AiTurn(List<AiBlock> Blocks, string StopReason, long InputTokens, long OutputTokens);

public enum AiFailureKind { Timeout, RateLimited, Provider, NotConfigured }

public class AiProviderException(AiFailureKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiFailureKind Kind { get; } = kind;
}

/// <summary>The one seam to the model vendor. CI uses a scripted fake; production uses <see cref="AnthropicAiModelClient"/>.</summary>
public interface IAiModelClient
{
    bool IsConfigured { get; }
    Task<AiTurn> CompleteAsync(AiRequest request, CancellationToken cancellationToken);
}

public class AiOptions
{
    public const string Section = "AI";
    /// <summary>Default per the ticket (NFR-105-5); pin another model via AI__Model.</summary>
    public string Model { get; set; } = "claude-sonnet-5-5";
    public int MaxTokens { get; set; } = 2048;
    public int MaxToolTurns { get; set; } = 6;
    public int RequestTimeoutSeconds { get; set; } = 60;
    public int PerUserPerHour { get; set; } = 20;
    public int PerTenantPerDay { get; set; } = 200;
    public long MonthlyTokenBudgetPerTenant { get; set; } = 2_000_000;
    public int MaxQuestionLength { get; set; } = 1000;
    /// <summary>Estimate only (USD per million tokens) for the usage log; defaults match claude-sonnet-5-5 list price.</summary>
    public decimal InputUsdPerMTok { get; set; } = 2m;
    public decimal OutputUsdPerMTok { get; set; } = 10m;
}
