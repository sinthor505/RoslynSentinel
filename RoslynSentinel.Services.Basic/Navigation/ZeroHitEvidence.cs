// DTO-EXEMPT: static helper, not a DTO.
using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>
/// The edit notes of a search that matched nothing. Returns findings only; the caller attaches them to its response.
/// </summary>
internal static class ZeroHitEvidence
{
    /// <summary>
    /// A symbol search first tries the recorded edit effect for its query (<see cref="EditEffectEvidence"/>); when that names a
    /// rename or move, it replaces the attribution lookup (<see cref="NotFoundEvidence.ForZeroHitSearch"/>). Empty for a blank query.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> For(SearchMode mode, string? query, string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        // TODO: a symbol not-found text can already hold the same edit-effect fact (SpeculativeAdvice.Resolve), so the fact is then in both the hint and this finding.
        if (mode == SearchMode.symbol && EditEffectEvidence.ForCurrentCall(ToolErrorCode.NotFound) is { Count: > 0 } effectNotes)
        {
            if (ToolCallContext.Current is { } effectContext)
            {
                effectContext.HasEditEffectFact = true;
            }

            return effectNotes;
        }

        return NotFoundEvidence.ForZeroHitSearch(solutionRoot, query, isRegex: false);
    }
}
