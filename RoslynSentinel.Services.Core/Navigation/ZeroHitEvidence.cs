// DTO-EXEMPT: static helper, not a DTO.
using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Services.Core.Navigation;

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

        // The not-found hint text already holds the edit-effect fact (SpeculativeAdvice.Resolve), which also replaces the attribution lookup.
        if (mode == SearchMode.symbol && OperationContext.Current?.HasEditEffectFact == true)
        {
            return [];
        }

        if (mode == SearchMode.symbol && EditEffectEvidence.ForCurrentCall(FailureCode.NotFound) is { Count: > 0 } effectNotes)
        {
            if (OperationContext.Current is { } effectContext)
            {
                effectContext.HasEditEffectFact = true;
            }

            return effectNotes;
        }

        return NotFoundEvidence.ForZeroHitSearch(solutionRoot, query, isRegex: false);
    }
}
