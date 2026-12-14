using System.Text.Json;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>
/// Reads the failure content of a tool result that carries its failure in the payload (no <c>errorData</c>), so loop
/// detection compares and reports what failed rather than the whole result, whose durations and ids differ per call.
/// </summary>
public static class PayloadFailureText
{
    /// <summary>
    /// Joins, in order: each <c>hints[]</c> entry, <c>successData.detail</c>, and the raw JSON of
    /// <c>successData.failureSummary</c> and <c>successData.errorSummary</c>. Null when the result has none of them.
    /// </summary>
    public static string? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var parts = new List<string>();
        if (root.TryGetProperty(WireKeys.Hints, out var hints) && hints.ValueKind == JsonValueKind.Array)
        {
            foreach (var hint in hints.EnumerateArray())
            {
                if (ReadHint(hint) is { } line)
                {
                    parts.Add(line);
                }
            }
        }

        if (root.TryGetProperty(WireKeys.SuccessData, out var data) && data.ValueKind == JsonValueKind.Object)
        {
            if (ReadString(data, "detail") is { } detail)
            {
                parts.Add(detail);
            }

            foreach (var name in new[] { "failureSummary", "errorSummary" })
            {
                // An empty list says nothing about the failure; keeping it would make unrelated failures read equal.
                if (data.TryGetProperty(name, out var summary)
                    && summary.ValueKind != JsonValueKind.Null
                    && !(summary.ValueKind == JsonValueKind.Array && summary.GetArrayLength() == 0))
                {
                    parts.Add(summary.GetRawText());
                }
            }
        }

        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    private static string? ReadHint(JsonElement hint)
    {
        if (hint.ValueKind != JsonValueKind.Object || ReadString(hint, "text") is not { } text)
        {
            return null;
        }

        if (ReadString(hint, "tool") is not { } tool)
        {
            return text;
        }

        var arguments = hint.TryGetProperty("arguments", out var values) && values.ValueKind == JsonValueKind.Object
            ? string.Join(", ", values.EnumerateObject().Select(a => $"{a.Name}={a.Value}"))
            : "";
        return $"{tool}({arguments}) {text}";
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;
}
