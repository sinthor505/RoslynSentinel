using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;

namespace RoslynSentinel.Rendering;

/// <summary>Fills the retry call into the candidate rows of an error's structured detail.</summary>
public static class CandidateRowRendering
{
    /// <summary>
    /// <paramref name="detail"/> with each <see cref="AmbiguousCandidate"/> rendered for the current call's tool (else
    /// <paramref name="toolName"/>) and arguments; other items are kept. Null when there is nothing to fill.
    /// </summary>
    public static IReadOnlyList<object>? Fill(IReadOnlyList<object>? detail, string? toolName)
    {
        var context = ToolCallContext.Current;
        var name = context?.ToolName is { Length: > 0 } current ? current : toolName;
        if (string.IsNullOrWhiteSpace(name) || detail is null || !detail.Any(item => item is AmbiguousCandidate))
        {
            return null;
        }

        return detail
            .Select(item => item is AmbiguousCandidate row ? CandidateCallRenderer.RenderRow(row, name, context?.Arguments) : item)
            .ToList();
    }
}
