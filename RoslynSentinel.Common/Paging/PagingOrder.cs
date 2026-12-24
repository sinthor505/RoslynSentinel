namespace RoslynSentinel.Common.Paging;

/// <summary>
/// How the lists of a <see cref="SequenceDescriptor"/> are walked into one ordered sequence of units.
/// </summary>
// TODO: stays in Common because the Common stayer SequenceDescriptor has it as a member; re-check in 6e
public enum PagingOrder
{
    /// <summary>Round-robin over the lists in declared order; an exhausted list is skipped. The default.</summary>
    Interleaved,

    /// <summary>The first list in full, then the second, and so on.</summary>
    Linear,
}
