namespace RoslynSentinel.Engines.RoslynFeatures;

public enum RoslynFeatureKind
{
    Refactoring,
    CodeFix,
    Analyzer,
}

public sealed record ProviderKey(RoslynFeatureKind Kind, string Name);

// TODO: fill the pinned export names (Step 3)
public static class ProviderKeys
{
    public static readonly ProviderKey InlineTemporary = new(RoslynFeatureKind.Refactoring, "");
    public static readonly ProviderKey MoveType = new(RoslynFeatureKind.Refactoring, "");
    public static readonly ProviderKey SyncNamespace = new(RoslynFeatureKind.Refactoring, "");
    public static readonly ProviderKey ExtractInterface = new(RoslynFeatureKind.Refactoring, "");
    public static readonly ProviderKey UseIndexOperatorFixer = new(RoslynFeatureKind.CodeFix, "");
    public static readonly ProviderKey UseIndexOperatorAnalyzer = new(RoslynFeatureKind.Analyzer, "");
}
