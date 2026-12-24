using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Services.Basic.Snippets;

/// <summary>One closest window of a snippet miss, reduced to where it starts and how close it scored (no file lines).</summary>
/// <param name="StartLine">1-based line in the file where the window starts.</param>
/// <param name="Score">Similarity score in 0..1; higher is closer.</param>
public sealed record SnippetWindowScore(int StartLine, double Score);

/// <summary>
/// The typed closest-window scores of one batchEdits item whose oldContent matched at no tier: an item of
/// <c>errorData.structuredDetail</c> on a rejected ReplaceSnippet batch. Compact on purpose: the error text already
/// lists each window's lines, so only the scores are repeated here. The property names closestWindows and
/// closestWindowTotalCount match <see cref="SnippetFailureDetail"/>, which a single (non-batch) refusal carries in full.
/// </summary>
/// <param name="BatchIndex">0-based position of the item in batchEdits.</param>
/// <param name="ClosestWindows">The listed windows, best first; empty when no window reached the similarity floor.</param>
/// <param name="ClosestWindowTotalCount">How many windows existed before the engine cap.</param>
public sealed record BatchSnippetMiss(int BatchIndex, IReadOnlyList<SnippetWindowScore> ClosestWindows, int ClosestWindowTotalCount)
{
    /// <summary>The compact item for a failed snippet lookup, or null when the failure was not a no-match (ambiguity, selector or tier outcomes carry no window scores).</summary>
    public static BatchSnippetMiss? From(int batchIndex, SnippetFailureDetail? detail)
    {
        if (detail is null || detail.Outcome != "NoMatch")
        {
            return null;
        }

        return new BatchSnippetMiss(
            batchIndex,
            detail.ClosestWindows.Select(w => new SnippetWindowScore(w.StartLine, w.Score)).ToList(),
            detail.ClosestWindowTotalCount);
    }
}
