using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Common.NotFound;

/// <summary>
/// The single point where a not-found builder's speculative sentence is produced. Such a sentence is a hedge that the
/// server cannot verify, for example "A file read earlier under this name may since have been renamed or moved.", "If none
/// of these is the symbol you meant, it does not exist in this solution." or a "typo, renamed, moved or removed" style
/// remark. A builder passes the sentence through <see cref="Resolve"/> at its single exit point so that a later step can
/// replace the hedge with a recorded fact (an edit effect of an earlier call in this session) without touching every builder.
/// Without an effect fact for the current call (no context, no term, no index, no matching effect) the produced text is
/// byte-identical to the hedge passed in. Only the hedge SENTENCE goes through it, never a candidate list or other facts and
/// options around it.
/// </summary>
public static class SpeculativeAdvice
{
    /// <summary>
    /// Returns the sentence to render in place of <paramref name="hedge"/>: the fact sentence of a recorded edit effect for the current
    /// call's missing term (<see cref="EditEffectEvidence.FactForCurrentCall"/>) when there is one, otherwise <paramref name="hedge"/>
    /// unchanged, as given (an empty or multi-line string included). When the fact is returned, the current call's
    /// <see cref="OperationContext.HasEditEffectFact"/> is set so that <see cref="NotFoundEvidence"/> does not add the same fact again. Never throws.
    /// </summary>
    public static string Resolve(string hedge)
    {
        // NOTE: Resolve keys on ToolCallContext.MissingTerm only, so a builder whose hedge is about a different name (an insert anchor, a member list) could get a fact about the call's term.
        try
        {
            var fact = EditEffectEvidence.FactForCurrentCall();
            if (fact is null)
            {
                return hedge;
            }

            if (OperationContext.Current is { } context)
            {
                context.HasEditEffectFact = true;
            }

            return fact;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Speculative advice lookup failed: {ex}");
            return hedge;
        }
    }

    /// <summary>
    /// Like <see cref="Resolve"/>, for a hedge about a missing FILE: the fact sentence is a recorded file delete or move of the current call's
    /// <see cref="OperationContext.TargetFilePath"/> (<see cref="EditEffectEvidence.FileFactForCurrentCall"/>); otherwise
    /// <paramref name="hedge"/> unchanged. Sets <see cref="OperationContext.HasEditEffectFact"/> when the fact is returned. Never throws.
    /// </summary>
    public static string ResolveForFile(string hedge)
    {
        try
        {
            var fact = EditEffectEvidence.FileFactForCurrentCall();
            if (fact is null)
            {
                return hedge;
            }

            if (OperationContext.Current is { } context)
            {
                context.HasEditEffectFact = true;
            }

            return fact;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Speculative advice file lookup failed: {ex}");
            return hedge;
        }
    }
}
