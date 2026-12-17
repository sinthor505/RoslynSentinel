using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>A contextSnippet plus symbolName resolves the one symbol that name stands for inside the snippet.</summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class SnippetNamedSymbolResolutionTests
{
    private const string FileName = "Named.cs";

    private const string Source = @"
public class Named
{
    public void Run(string? containingType = null)
    {
    }

    void Callee(string value)
    {
    }

    void Caller(string value)
    {
        Callee(value: value);
    }

    bool Check(string value)
    {
        return string.IsNullOrEmpty(value: value);
    }

    int Sum()
    {
        var total = 1;
        return total;
    }
}

public class First
{
    // first
    void Same(string item)
    {
        Other(item: item);
    }

    void Other(string item)
    {
    }
}

public class Second
{
    // second
    void Same(string item)
    {
    }
}
";

    private IWorkspaceManager _workspaceManager = null!;
    private Document _document = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, Source)]);
        _workspaceManager.SetTestSolution(solution);
        _document = solution.Projects.Single().Documents.Single(d => d.Name == FileName);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private Task<ISymbol?> ResolveAsync(string snippet, string name, string? lineBefore = null)
        => SnippetSymbolLocator.FindNamedSymbolInSnippetAsync(_document, snippet, name, lineBefore, null, CancellationToken.None);

    private static int DeclarationLine(ISymbol symbol)
        => symbol.Locations[0].GetLineSpan().StartLinePosition.Line + 1;

    [Test]
    public async Task DeclarationSnippet_ResolvesTheParameter()
    {
        var symbol = await ResolveAsync("string? containingType = null", "containingType");

        Assert.That(symbol, Is.InstanceOf<IParameterSymbol>());
        Assert.That(symbol!.Name, Is.EqualTo("containingType"));
        Assert.That(symbol.ContainingSymbol.Name, Is.EqualTo("Run"));
    }

    [Test]
    public async Task NamedArgumentLabelAndValue_IsAmbiguous()
    {
        var ambiguous = await Assert.ThrowsAsync<AmbiguousTargetException>(() => ResolveAsync("Callee(value: value);", "value"));

        Assert.That(ambiguous!.Candidates, Has.Count.EqualTo(2));
        Assert.That(ambiguous.Candidates!.Select(c => c.Kind), Is.All.EqualTo("parameter"));
        Assert.That(
            ambiguous.Candidates!.Select(c => c.ContextSnippet),
            Is.EquivalentTo(new[] { "void Callee(string value)", "void Caller(string value)" }));
    }

    [TestCase("Callee(value: value);", "value")]
    [TestCase("Other(item: item);", "item")]
    public async Task AmbiguousCandidates_RetryResolvesEachCandidate(string snippet, string name)
    {
        var ambiguous = await Assert.ThrowsAsync<AmbiguousTargetException>(() => ResolveAsync(snippet, name));

        Assert.That(ambiguous!.Candidates, Has.Count.EqualTo(2));
        foreach (var candidate in ambiguous.Candidates!)
        {
            Assert.That(candidate.FilePath, Is.EqualTo(_document.FilePath ?? _document.Name));

            var symbol = await ResolveAsync(candidate.ContextSnippet, name, candidate.LineBefore);

            Assert.That(symbol, Is.InstanceOf<IParameterSymbol>());
            Assert.That(DeclarationLine(symbol!), Is.EqualTo(candidate.Line));
            Assert.That(symbol!.ToDisplayString(), Is.EqualTo(candidate.Signature));
        }
    }

    [Test]
    public async Task NameNotInSnippet_ReturnsNull()
    {
        var symbol = await ResolveAsync("Callee(value: value);", "total");

        Assert.That(symbol, Is.Null);
    }

    [Test]
    public async Task NamedArgumentToMetadataCallee_ResolvesOwnParameter()
    {
        var symbol = await ResolveAsync("string.IsNullOrEmpty(value: value);", "value");

        Assert.That(symbol, Is.InstanceOf<IParameterSymbol>());
        Assert.That(symbol!.ContainingSymbol.Name, Is.EqualTo("Check"));
    }

    [TestCase("var total = 1;")]
    [TestCase("return total;")]
    public async Task Local_UseAndDeclaration_ResolveTheLocal(string snippet)
    {
        var symbol = await ResolveAsync(snippet, "total");

        Assert.That(symbol, Is.InstanceOf<ILocalSymbol>());
        Assert.That(symbol!.ContainingSymbol.Name, Is.EqualTo("Sum"));
    }
}
