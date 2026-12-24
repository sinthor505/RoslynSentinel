namespace RoslynSentinel.Common.Paging;

/// <summary>
/// The resolved pageable sequence of a result envelope (<c>SequencePager.ResolveSequence</c>): which nodes
/// hold the units and in which order they are walked. Deterministic for a given envelope, so the same descriptor
/// can be rebuilt later from the stored result.
/// </summary>
/// <param name="Kind">The kind of sequence; <see cref="SequenceKind.None"/> means the caller keeps using <c>ResultPager.Fit</c>.</param>
/// <param name="Paths">
/// Canonical wire paths (<c>successData.callers</c>; <c>successData</c> for a bare array or string). One path for
/// <see cref="SequenceKind.Lines"/>, one or more for <see cref="SequenceKind.Lists"/>, empty for None.
/// </param>
/// <param name="Order">How the lists are walked; irrelevant for Lines and None.</param>
/// <param name="MaxUnitChars">Lines only: a line longer than this many characters is split into chunks of this size, each one unit.</param>
// TODO: stays in Common because the Common stayer LargeResultHelper.StoreEnvelopeAsync (called by Services.Basic ResidualMentionSummarizer) takes it; re-check in 6e
public sealed record SequenceDescriptor(SequenceKind Kind, IReadOnlyList<string> Paths, PagingOrder Order, int MaxUnitChars)
{
    /// <summary>The descriptor of a result that has no pageable sequence.</summary>
    public static SequenceDescriptor None { get; } = new(SequenceKind.None, [], PagingOrder.Interleaved, 0);
}
