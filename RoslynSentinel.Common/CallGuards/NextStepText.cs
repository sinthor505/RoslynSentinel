using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>Reads the "Next step: " hint that a tool error text carries.</summary>
public static class NextStepText
{
    /// <summary>The marker that introduces the next step in a tool error text.</summary>
    public const string Marker = "Next step: ";

    /// <summary>The text after "Next step: " to the end of its line, verbatim; null when the error has none.</summary>
    public static string? Extract(string errorText)
    {
        var start = errorText.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start += Marker.Length;
        var end = errorText.IndexOfAny(['\r', '\n'], start);
        var step = (end < 0 ? errorText[start..] : errorText[start..end]).Trim();
        return step.Length == 0 ? null : step;
    }

    /// <summary>
    /// The first NextCall hint of a serialized failure body (<c>hints[]</c> items with <c>tool</c> and <c>arguments</c>),
    /// as the one-line call <c>Tool(name: "value", ...)</c> in wire order; null when the body is not a JSON object or has
    /// no such hint. Values are quoted and escaped, so the call never spans lines.
    /// </summary>
    public static string? ReadHintCall(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty(Envelope.WireKeys.Hints, out var hints)
                || hints.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return null;
            }

            foreach (var hint in hints.EnumerateArray())
            {
                if (hint.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !hint.TryGetProperty("kind", out var kind)
                    || kind.ValueKind != System.Text.Json.JsonValueKind.String
                    || kind.GetString() != nameof(ResponseHintKind.NextCall)
                    || !hint.TryGetProperty("tool", out var tool)
                    || tool.ValueKind != System.Text.Json.JsonValueKind.String
                    || string.IsNullOrEmpty(tool.GetString()))
                {
                    continue;
                }

                var parts = new List<string>();
                if (hint.TryGetProperty("arguments", out var arguments) && arguments.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var argument in arguments.EnumerateObject())
                    {
                        var value = argument.Value.ValueKind == System.Text.Json.JsonValueKind.String
                            ? Quote(argument.Value.GetString()!)
                            : argument.Value.GetRawText();
                        parts.Add($"{argument.Name}: {value}");
                    }
                }

                return $"{tool.GetString()}({string.Join(", ", parts)})";
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Plain text body: it carries no hints.
        }

        return null;
    }

    private static string Quote(string value) =>
        "\"" + value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}
