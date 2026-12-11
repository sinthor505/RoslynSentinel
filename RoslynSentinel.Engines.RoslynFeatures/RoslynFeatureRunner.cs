using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed class RoslynFeatureRunner(RoslynFeatureHost host)
{
    private readonly RoslynFeatureHost _host = host;

    // A safety cap, not a measured number; the one definition.
    public const int DefaultMaxFixes = 100;

    public Task<FeatureResult> RunRefactoringAsync(Document document, TextSpan span, ProviderKey provider, ActionSelector selector, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 5)

    public Task<IReadOnlyList<Diagnostic>> RunAnalyzerAsync(Document document, ProviderKey analyzer, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> RunCodeFixAsync(Document document, Diagnostic diagnostic, ProviderKey fixer, ActionSelector selector, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> FixAllInDocumentAsync(Document document, ProviderKey analyzer, ProviderKey fixer, ActionSelector selector, int maxFixes, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> RunExtractInterfaceAsync(Document document, TextSpan span, ExtractInterfaceRequest request, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 10)
}
