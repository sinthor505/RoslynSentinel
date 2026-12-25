using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>A contextSnippet resolves the member it declares, and name lookups find positional record properties.</summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class SnippetDeclaredNameResolutionTests
{
    private const string FileName = "Outcome.cs";

    private const string Source = @"
using System.Collections.Generic;

public class Report { }

public record Outcome(
    int Count,
    List<Report>? Findings = null,
    Report? Validation = null);

public record Other(string Findings);

public class Pair
{
    private int first, second;

    public int Use(Outcome outcome) => outcome.Count;
}
";

    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;
    private Document _document = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, Source)]);
        _workspaceManager.SetTestSolution(solution);
        _document = solution.Projects.Single().Documents.Single(d => d.Name == FileName);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [TestCase("    List<Report>? Findings = null,", "Findings")]
    [TestCase("Report? Validation = null", "Validation")]
    [TestCase("int Count,", "Count")]
    public async Task SnippetStartingWithAType_ResolvesTheDeclaredProperty(string snippet, string expected)
    {
        var symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(_document, snippet, expected, null, null, CancellationToken.None);

        Assert.That(symbol, Is.InstanceOf<IPropertySymbol>());
        Assert.That(symbol!.Name, Is.EqualTo(expected));
        Assert.That(symbol.ContainingType.Name, Is.EqualTo("Outcome"));
    }

    [Test]
    public async Task SnippetThatDeclaresNothing_ResolvesTheReferencedSymbol()
    {
        var symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(_document, "outcome.Count;", "outcome", null, null, CancellationToken.None);

        Assert.That(symbol, Is.InstanceOf<IParameterSymbol>());
        Assert.That(symbol!.Name, Is.EqualTo("outcome"));
    }

    [Test]
    public async Task SnippetDeclaringTheNameTwice_IsAmbiguousAndEachCandidateSelectsOne()
    {
        const string snippet = "List<Report>? Findings = null,\n    Report? Validation = null);\n\npublic record Other(string Findings);";

        var ambiguous = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => SnippetSymbolLocator.FindSymbolAtSnippetAsync(_document, snippet, "Findings", null, null, CancellationToken.None));

        var owners = new List<string>();
        foreach (var candidate in ambiguous!.Candidates!)
        {
            var symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(_document, candidate.ContextSnippet, "Findings", candidate.LineBefore, null, CancellationToken.None);
            owners.Add(symbol!.ContainingType.Name);
        }

        Assert.That(owners, Is.EqualTo(new[] { "Outcome", "Other" }));
    }

    [Test]
    public async Task NamedLookup_PicksTheNamedSibling()
    {
        var symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(
            _document, "private int first, second;", "second", null, null, CancellationToken.None);

        Assert.That(symbol?.Name, Is.EqualTo("second"));
    }

    [Test]
    public async Task NamedLookup_WithAnotherContainingType_ReturnsNull()
    {
        var symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(
            _document, "List<Report>? Findings = null,", "Findings", null, null, CancellationToken.None, "Other");

        Assert.That(symbol, Is.Null);
    }

    [Test]
    public async Task LocateSymbol_FindsAPositionalRecordProperty()
    {
        var locations = (await _engine.LocateSymbolAsync("Findings", "property", containingType: "Outcome")).Matches;

        Assert.That(locations, Has.Count.EqualTo(1));
        Assert.That(locations[0].SymbolKind, Is.EqualTo("Property"));
        Assert.That(locations[0].ContainingType, Is.EqualTo("Outcome"));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task FindCallers_ByContainingType_ResolvesThePositionalProperty(string? filePath)
    {
        var target = (await _engine.FindCallersWithTargetAsync(filePath, "Findings", containingType: "Outcome")).Target.Symbol;

        Assert.That(target, Is.InstanceOf<IPropertySymbol>());
        Assert.That(target!.ContainingType.Name, Is.EqualTo("Outcome"));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task FindCallers_NameDeclaredByTwoRecords_IsAmbiguous(string? filePath)
    {
        await Assert.ThrowsAsync<AmbiguousTargetException>(() => _engine.FindCallersWithTargetAsync(filePath, "Findings"));
    }
}
