namespace RoslynSentinel.Common;

/// <summary>
/// The wire shape of ambiguous-candidate structured detail lives here.
/// </summary>
public static class ToolErrorDetail
{
    /// <summary>
    /// Structured detail for an ambiguous-match failure: the candidates as objects, or null when there are none.
    /// Shared by every ambiguity mapping so the wire shape is defined in one place.
    /// </summary>
    public static IReadOnlyList<object>? ToStructuredDetail(IReadOnlyList<AmbiguousCandidate>? candidates)
    {
        if (candidates is not { Count: > 0 })
            return null;
        return candidates.Cast<object>().ToList();
    }
}
