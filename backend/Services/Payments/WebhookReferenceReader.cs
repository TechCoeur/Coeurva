using System.Text.Json;
using System.Web;

namespace Coeurva.Api.Services.Payments;

/// <summary>Tolerant extraction of candidate ids from a webhook body (JSON anywhere ≤3 levels deep, or form-encoded).</summary>
internal static class WebhookReferenceReader
{
    public static List<string> Read(string rawBody, string? contentType, string[] keys)
    {
        var found = new List<string>();

        if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true || rawBody.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                Collect(doc.RootElement, keys, found, depth: 0);
            }
            catch (JsonException) { /* not JSON — fall through to form parsing */ }
        }

        if (found.Count == 0)
        {
            var form = HttpUtility.ParseQueryString(rawBody);
            foreach (var k in keys)
                if (form[k] is { Length: > 0 } v) found.Add(v);
        }
        return found.Distinct().ToList();
    }

    private static void Collect(JsonElement el, string[] keys, List<string> found, int depth)
    {
        if (depth > 3 || el.ValueKind != JsonValueKind.Object) return;
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String && keys.Contains(prop.Name) && prop.Value.GetString() is { Length: > 0 } s)
                found.Add(s);
            else if (prop.Value.ValueKind == JsonValueKind.Object)
                Collect(prop.Value, keys, found, depth + 1);
        }
    }
}
