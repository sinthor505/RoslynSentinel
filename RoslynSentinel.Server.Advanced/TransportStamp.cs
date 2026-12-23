using System.Globalization;
using System.Text.Json;

using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Appends transport-level properties (workspace version, server binary staleness, launch warning) to
/// the end of a tool response's JSON object text by string splicing, so no JSON is parsed or re-emitted.
/// Text that is not a JSON object shape is returned unchanged.
/// </summary>
public static class TransportStamp
{
    /// <summary>Property name for the workspace version stamp.</summary>
    public const string WorkspaceVersionKey = "workspaceVersion";

    /// <summary>Property name for the server binary staleness stamp.</summary>
    public const string ServerBinaryStaleKey = "isServerBinaryStale";

    /// <summary>Property name for the launch warning stamp.</summary>
    public const string LaunchWarningKey = "launchWarning";

    /// <summary>
    /// True when <paramref name="text"/>, ignoring surrounding white space, starts with '{' and ends with '}'.
    /// False for null, empty or white-space text.
    /// </summary>
    public static bool CanStamp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.AsSpan().Trim();
        return trimmed[0] == '{' && trimmed[^1] == '}';
    }

    /// <summary>
    /// Inserts the non-null values as the last properties of the object in <paramref name="text"/>, just
    /// before its final '}', in the order isServerBinaryStale, launchWarning, workspaceVersion. Returns
    /// <paramref name="text"/> unchanged when it is not stampable or when all three values are null.
    /// </summary>
    public static string Append(string text, int? workspaceVersion, bool? isServerBinaryStale, string? launchWarning)
    {
        if (!CanStamp(text))
        {
            return text;
        }

        var fragments = new List<string>(3);

        if (isServerBinaryStale is bool stale)
        {
            fragments.Add($"\"{ServerBinaryStaleKey}\":{(stale ? "true" : "false")}");
        }

        if (launchWarning is not null)
        {
            var escaped = JsonSerializer.Serialize(launchWarning, SentinelToolFactory.WireSerializerOptions);
            fragments.Add($"\"{LaunchWarningKey}\":{escaped}");
        }

        if (workspaceVersion is int version)
        {
            fragments.Add($"\"{WorkspaceVersionKey}\":{version.ToString(CultureInfo.InvariantCulture)}");
        }

        if (fragments.Count == 0)
        {
            return text;
        }

        var open = text.IndexOf('{');
        var close = text.LastIndexOf('}');
        var isEmptyObject = text.AsSpan(open + 1, close - open - 1).IsWhiteSpace();
        var insertion = (isEmptyObject ? string.Empty : ",") + string.Join(",", fragments);

        return text.Insert(close, insertion);
    }
}
