using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed class RoslynFeatureHost
{
    private readonly IEnumerable<CodeRefactoringProvider> _extraRefactorings;

    // TODO: lazy MEF composition (Step 3)
    public static RoslynFeatureHost Instance { get; } = new(Array.Empty<CodeRefactoringProvider>());

    // TODO: lazy MEF composition (Step 3)
    internal RoslynFeatureHost(IEnumerable<CodeRefactoringProvider> extraRefactorings)
    {
        _extraRefactorings = extraRefactorings;
    }

    public bool TryGetRefactoring(ProviderKey key, out CodeRefactoringProvider provider)
        => throw new NotImplementedException(); // TODO: implement (Step 3)

    public bool TryGetCodeFix(ProviderKey key, out CodeFixProvider provider)
        => throw new NotImplementedException(); // TODO: implement (Step 3)

    public bool TryGetAnalyzer(ProviderKey key, out DiagnosticAnalyzer provider)
        => throw new NotImplementedException(); // TODO: implement (Step 3)

    public IReadOnlyList<ProviderKey> Keys(RoslynFeatureKind kind)
        => throw new NotImplementedException(); // TODO: implement (Step 3)
}
