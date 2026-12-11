using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class ProviderKeyPinTests
{
    private static readonly RoslynFeatureHost Host = RoslynFeatureHost.Instance;

    [Test]
    public void EveryDeclaredKeyResolvesToExactlyOneExportOfExpectedType()
    {
        var refactorings = new (ProviderKey Key, string TypeFullName)[]
        {
            (ProviderKeys.InlineTemporary, "Microsoft.CodeAnalysis.CSharp.CodeRefactorings.InlineTemporary.CSharpInlineTemporaryCodeRefactoringProvider"),
            (ProviderKeys.MoveType, "Microsoft.CodeAnalysis.CodeRefactorings.MoveType.MoveTypeCodeRefactoringProvider"),
            (ProviderKeys.SyncNamespace, "Microsoft.CodeAnalysis.CSharp.CodeRefactorings.SyncNamespace.CSharpSyncNamespaceCodeRefactoringProvider"),
            (ProviderKeys.ExtractInterface, "Microsoft.CodeAnalysis.ExtractInterface.ExtractInterfaceCodeRefactoringProvider"),
        };
        foreach (var (key, typeFullName) in refactorings)
        {
            Assert.That(Host.TryGetRefactoring(key, out var provider), Is.True, key.Name);
            Assert.That(provider.GetType().FullName, Is.EqualTo(typeFullName), key.Name);
            Assert.That(Host.Keys(RoslynFeatureKind.Refactoring).Count(k => k == key), Is.EqualTo(1), key.Name);
        }

        Assert.That(Host.TryGetCodeFix(ProviderKeys.UseIndexOperatorFixer, out var fixer), Is.True);
        Assert.That(fixer.GetType().FullName, Is.EqualTo("Microsoft.CodeAnalysis.CSharp.UseIndexOrRangeOperator.CSharpUseIndexOperatorCodeFixProvider"));
        Assert.That(Host.Keys(RoslynFeatureKind.CodeFix).Count(k => k == ProviderKeys.UseIndexOperatorFixer), Is.EqualTo(1));

        Assert.That(Host.TryGetAnalyzer(ProviderKeys.UseIndexOperatorAnalyzer, out var analyzer), Is.True);
        Assert.That(analyzer.GetType().FullName, Is.EqualTo("Microsoft.CodeAnalysis.CSharp.UseIndexOrRangeOperator.CSharpUseIndexOperatorDiagnosticAnalyzer"));
        Assert.That(Host.Keys(RoslynFeatureKind.Analyzer).Count(k => k == ProviderKeys.UseIndexOperatorAnalyzer), Is.EqualTo(1));
    }

    [Test]
    public void CSharpExportNamesAreNonEmptyAndUniquePerKind()
    {
        foreach (var kind in Enum.GetValues<RoslynFeatureKind>())
        {
            var keys = Host.Keys(kind);
            Assert.That(keys, Is.Not.Empty, kind.ToString());
            Assert.That(keys.Select(k => k.Name), Has.None.Empty, kind.ToString());
            Assert.That(keys.Select(k => k.Name), Is.Unique, kind.ToString());
            Assert.That(keys.Select(k => k.Kind), Has.All.EqualTo(kind), kind.ToString());
        }
    }

    [Test]
    public void ExportCountsAreAtLeastTheProbedCounts()
    {
        Assert.That(Host.Keys(RoslynFeatureKind.Refactoring).Count, Is.GreaterThanOrEqualTo(81));
        Assert.That(Host.Keys(RoslynFeatureKind.CodeFix).Count, Is.GreaterThanOrEqualTo(169));
        Assert.That(Host.Keys(RoslynFeatureKind.Analyzer).Count, Is.GreaterThanOrEqualTo(121));
    }

    [Test]
    public void UseIndexOperatorAnalyzerAndFixerCoverIde0056()
    {
        Assert.That(Host.TryGetAnalyzer(ProviderKeys.UseIndexOperatorAnalyzer, out var analyzer), Is.True);
        Assert.That(analyzer.SupportedDiagnostics.Select(d => d.Id), Does.Contain("IDE0056"));

        Assert.That(Host.TryGetCodeFix(ProviderKeys.UseIndexOperatorFixer, out var fixer), Is.True);
        Assert.That(fixer.FixableDiagnosticIds, Does.Contain("IDE0056"));
    }
}
