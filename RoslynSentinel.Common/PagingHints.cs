using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Common;

/// <summary>
/// How the lists of a <see cref="SequenceDescriptor"/> are walked into one ordered sequence of units.
/// </summary>
public enum PagingOrder
{
    /// <summary>Round-robin over the lists in declared order; an exhausted list is skipped. The default.</summary>
    Interleaved,

    /// <summary>The first list in full, then the second, and so on.</summary>
    Linear,
}

/// <summary>
/// Server-side mark on a result's paging state. Set on <see cref="SentinelCallToolResult{TSuccess}.Paging"/>;
/// never serialized.
/// </summary>
/// <param name="AlreadyPaged">
/// True on a page that <c>GetLargeResult</c> built from a stored sequence: the page is already cut to the budget by
/// <see cref="SequencePager"/>, so the marshaller returns it unchanged even when one oversize unit leaves it over budget
/// (never a new <c>resultId</c> and never a second cut).
/// </param>
public sealed record PagingHints(bool AlreadyPaged = false)
{
    /// <summary>
    /// The hints for a page the tool already cut to the budget (<see cref="AlreadyPaged"/>), and the one place that flag is
    /// produced. It also raises <see cref="OversizeUnitSignal"/> for the current call, because the request-filter backstop
    /// (<c>CreateLargeResultOffloadFilter</c>) must not store such a page under a new <c>resultId</c> when one oversize unit leaves
    /// it over budget, in EVERY marshaller mode: with the switch off no marshaller is registered, so the marshaller cannot
    /// raise it. The signal is per call (async-local, opened by the filter around one tool call) and a strict no-op when
    /// none is open, so no other tool's oversize response is ever skipped. Call it while building the page, on the tool's
    /// own async flow.
    /// </summary>
    public static PagingHints ForAlreadyPagedPage()
    {
        OversizeUnitSignal.Raise();
        return new PagingHints(AlreadyPaged: true);
    }
}
