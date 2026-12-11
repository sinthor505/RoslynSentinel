namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed record ActionSelector(string? Title = null, string? EquivalenceKey = null)
{
    public IReadOnlyList<ActionOffer> Match(IReadOnlyList<ActionOffer> offers)
        => throw new NotImplementedException(); // TODO: implement (Step 5)
}

public static class ActionSelectors
{
    public static readonly ActionSelector UseIndexOperatorFix = new(Title: "Use index operator");
}
