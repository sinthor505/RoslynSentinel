namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed record ActionSelector(string? Title = null, string? EquivalenceKey = null)
{
    // Exact ordinal-ignore-case Title and exact EquivalenceKey, each when non-null; both non-null must both match; both null matches nothing.
    public IReadOnlyList<ActionOffer> Match(IReadOnlyList<ActionOffer> offers)
    {
        if (Title is null && EquivalenceKey is null)
        {
            return [];
        }

        return offers
            .Where(o => (Title is null || string.Equals(o.Title, Title, StringComparison.OrdinalIgnoreCase))
                && (EquivalenceKey is null || string.Equals(o.EquivalenceKey, EquivalenceKey, StringComparison.Ordinal)))
            .ToList();
    }
}

public static class ActionSelectors
{
    public static readonly ActionSelector UseIndexOperatorFix = new(Title: "Use index operator");
}
