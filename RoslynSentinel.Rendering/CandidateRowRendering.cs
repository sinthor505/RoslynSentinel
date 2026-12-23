using RoslynSentinel.Common.Lookup;

using System.Text.Json;

namespace RoslynSentinel.Rendering;

/// <summary>Fills the retry call into the candidate rows of an error's structured detail.</summary>
public static class CandidateRowRendering
{
    /// <summary>
    /// <paramref name="detail"/> with each <see cref="AmbiguousCandidate"/> rendered for <paramref name="toolName"/> and
    /// <paramref name="arguments"/>; other items are kept. Null when there is nothing to fill.
    /// </summary>
    public static IReadOnlyList<object>? Fill(IReadOnlyList<object>? detail, string? toolName, IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        if (string.IsNullOrWhiteSpace(toolName) || detail is null || !detail.Any(item => item is AmbiguousCandidate))
        {
            return null;
        }

        return detail
            .Select(item => item is AmbiguousCandidate row ? CandidateCallRenderer.RenderRow(row, toolName, arguments) : item)
            .ToList();
    }
}
