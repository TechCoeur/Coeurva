using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace Coeurva.Api.Services.Ai;

/// <summary>Adapter over the official Anthropic SDK. The API key comes from server configuration only.</summary>
public class AnthropicAiModelClient(IConfiguration configuration) : IAiModelClient
{
    private readonly string? _apiKey = configuration["ANTHROPIC_API_KEY"] ?? configuration["Anthropic:ApiKey"];
    private AnthropicClient? _client;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<AiTurn> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new AiProviderException(AiFailureKind.NotConfigured, "AI is not configured.");
        _client ??= new AnthropicClient { ApiKey = _apiKey };

        var parameters = new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxTokens,
            System = request.System,
            Messages = request.Messages.Select(ToParam).ToList(),
            Tools = request.Tools.Select(t => (ToolUnion)ToTool(t)).ToList(),
        };

        try
        {
            var response = await _client.Messages.Create(parameters, cancellationToken: cancellationToken);
            var blocks = new List<AiBlock>();
            foreach (var block in response.Content)
            {
                if (block.TryPickText(out TextBlock? text))
                    blocks.Add(new AiText(text.Text, block.Json));
                else if (block.TryPickToolUse(out ToolUseBlock? use))
                    blocks.Add(new AiToolUse(use.ID, use.Name, JsonSerializer.SerializeToElement(use.Input), block.Json));
                else
                    blocks.Add(new AiOpaque(block.Json));
            }
            return new AiTurn(blocks, response.StopReason?.ToString() ?? "", response.Usage.InputTokens, response.Usage.OutputTokens);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiProviderException(AiFailureKind.Timeout, "The AI provider timed out.");
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new AiProviderException(AiFailureKind.RateLimited, "The AI provider is rate limiting requests.", ex);
        }
        catch (Exception ex) when (ex is AnthropicApiException or HttpRequestException)
        {
            throw new AiProviderException(AiFailureKind.Provider, "The AI provider returned an error.", ex);
        }
    }

    private static MessageParam ToParam(AiMessage m)
    {
        var content = new List<ContentBlockParam>();
        foreach (var b in m.Blocks)
        {
            switch (b)
            {
                case AiText { Raw: { } raw }: content.Add(new ContentBlockParam(raw)); break;
                case AiText t: content.Add(new TextBlockParam { Text = t.Text }); break;
                case AiToolUse { Raw: { } raw }: content.Add(new ContentBlockParam(raw)); break;
                case AiOpaque o: content.Add(new ContentBlockParam(o.Raw)); break;
                case AiToolResult r:
                    content.Add(new ToolResultBlockParam { ToolUseID = r.ToolUseId, Content = r.Content, IsError = r.IsError });
                    break;
            }
        }
        return m.Role == "assistant"
            ? new AssistantMessageParam { Content = content }
            : new UserMessageParam { Content = content };
    }

    private static Tool ToTool(AiToolDef t) => new()
    {
        Name = t.Name,
        Description = t.Description,
        InputSchema = new()
        {
            Properties = t.Properties.ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value)),
            Required = t.Required,
        },
    };
}

/// <summary>Used when no API key is configured: the feature fails soft (status "not_configured") and nothing is sent anywhere.</summary>
public class DisabledAiModelClient : IAiModelClient
{
    public bool IsConfigured => false;
    public Task<AiTurn> CompleteAsync(AiRequest request, CancellationToken cancellationToken) =>
        throw new AiProviderException(AiFailureKind.NotConfigured, "AI is not configured.");
}
