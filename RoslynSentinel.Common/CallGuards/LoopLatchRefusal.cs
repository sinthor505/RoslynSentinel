using System.Text.Json;
using System.Text.RegularExpressions;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.CallGuards;

public static class LoopLatchRefusal
{
    /// <summary>
    /// Stable text a refusal message carries right after the tool name; the harness detects a refusal by it
    /// (plus the TargetIneligible code), so do not reword it without changing <see cref="IsRefusalBody"/>'s callers.
    /// </summary>
    public const string RefusalMarker = " is DISABLED until another tool succeeds";

    /// <summary>
    /// True when <paramref name="resultJson"/> is this latch's refusal of <paramref name="toolName"/> (see <see cref="RefusalMessage"/>).
    /// </summary>
    public static bool IsRefusalBody(string toolName, string resultJson) => RefusalMessage(toolName, resultJson) is not null;

    /// <summary>
    /// The refusal message when <paramref name="resultJson"/> is this latch's refusal of <paramref name="toolName"/>: a failure
    /// body whose <c>errorData.errorCode</c> is <see cref="FailureCode.TargetIneligible"/> and whose message starts with
    /// "{toolName}" + <see cref="RefusalMarker"/>. Null for anything else, including text that is not JSON. Used by the harness.
    /// </summary>
    public static string? RefusalMessage(string toolName, string resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(WireShapeConverter.ToDefaultShape(resultJson));
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(WireKeys.ErrorData, out var errorData)
                && errorData.ValueKind == JsonValueKind.Object
                && errorData.TryGetProperty(WireKeys.ErrorCode, out var code)
                && code.ValueKind == JsonValueKind.String
                && code.GetString() == FailureCode.TargetIneligible
                && errorData.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String
                && (message.GetString() ?? "").StartsWith(toolName + RefusalMarker, StringComparison.Ordinal))
            {
                return message.GetString();
            }
        }
        catch (JsonException)
        {
            // Not JSON: not a refusal.
        }

        return null;
    }

    /// <summary>
    /// Harness side: after the first latch refusal of a tool, this many further calls of the same tool (each refused too) end the run
    /// with <c>AgentStopReason.LoopLatchIgnored</c>.
    /// </summary>
    public const int IgnoredRefusalLimit = 2;

}
