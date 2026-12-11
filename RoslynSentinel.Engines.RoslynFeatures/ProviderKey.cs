namespace RoslynSentinel.Engines.RoslynFeatures;

public enum RoslynFeatureKind
{
    Refactoring,
    CodeFix,
    Analyzer,
}

public sealed record ProviderKey(RoslynFeatureKind Kind, string Name);

/// <summary>Export names of the Microsoft.CodeAnalysis.CSharp.Features 5.12.0 providers (string literals; Roslyn's constants are internal).</summary>
public static class ProviderKeys
{
    public static readonly ProviderKey InlineTemporary = new(RoslynFeatureKind.Refactoring, "Inline Temporary Code Action Provider");
    public static readonly ProviderKey MoveType = new(RoslynFeatureKind.Refactoring, "Move Type To File Code Action Provider");
    public static readonly ProviderKey SyncNamespace = new(RoslynFeatureKind.Refactoring, "Sync Namespace and Folder Name Code Action Provider");
    public static readonly ProviderKey ExtractInterface = new(RoslynFeatureKind.Refactoring, "Extract Interface Code Action Provider");
    public static readonly ProviderKey UseIndexOperatorFixer = new(RoslynFeatureKind.CodeFix, "UseIndexOperator");
    public static readonly ProviderKey UseIndexOperatorAnalyzer = new(RoslynFeatureKind.Analyzer, "Microsoft.CodeAnalysis.CSharp.UseIndexOrRangeOperator.CSharpUseIndexOperatorDiagnosticAnalyzer");
}
