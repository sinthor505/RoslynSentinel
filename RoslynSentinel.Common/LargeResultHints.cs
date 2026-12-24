using System.Globalization;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Common;

/// <summary>
/// Hint text that points a model at GetLargeResult. Hints are built by <see cref="ToolCallHint"/> from the live tool
/// signature, so the call stays schema-valid. Every hint naming GetLargeResult must use these helpers.
/// </summary>
// TODO: stays in Common because Services.Basic ResidualMentionSummarizer and Common AppliedChangeSummary use it; re-check in 6e
public static class LargeResultHints
{
    /// <summary>Builds the complete GetLargeResult call for hints; every hint naming GetLargeResult must use this so required parameters stay in one place.</summary>
    /// <remarks><paramref name="path"/> is the internal path; it is mapped to the caller's wire shape here.</remarks>
    public static string FetchCall(string resultId, int? offset = null, string? path = null) =>
        ToolCallHint.Call("GetLargeResult", BuildPairs(resultId, offset, path));

    private static (string Name, string Value)[] BuildPairs(string resultId, int? offset, string? path)
    {
        var pairs = new List<(string Name, string Value)> { ("reason", "page through the stored result"), ("resultId", resultId) };
        if (offset is not null)
        {
            pairs.Add(("offset", offset.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrEmpty(path))
        {
            pairs.Add(("path", WirePaths.ToWire(path)));
        }

        return pairs.ToArray();
    }
}
