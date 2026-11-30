using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Basic;

// A top-level type has no containing type: its AmbiguousCandidate.ContainingType is empty (not its namespace's
// last segment) and the rendered candidate text carries no "in <namespace>" clause; a member still renders "in Type".
[TestFixture]
public class AmbiguousCandidateTopLevelTypeTests
{
    private const string Source =
        "namespace GitWorktree\n{\n    public class Widget\n    {\n        public void Run() { }\n    }\n}\n";

    private static (SemanticSymbolCandidate Type, SemanticSymbolCandidate Member) BuildCandidates()
    {
        var tree = CSharpSyntaxTree.ParseText(Source, path: "Widget.cs");
        var compilation = CSharpCompilation.Create(
            "AmbiguousCandidateFixture",
            [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var widget = compilation.GetTypeByMetadataName("GitWorktree.Widget")!;
        var run = widget.GetMembers("Run").Single();
        return (
            new SemanticSymbolCandidate(widget, "AmbiguousCandidateFixture", "Widget.cs", true),
            new SemanticSymbolCandidate(run, "AmbiguousCandidateFixture", "Widget.cs", true));
    }

    [Test]
    public void BuildAmbiguousCandidates_TopLevelType_HasEmptyContainingTypeAndMemberKeepsItsType()
    {
        var (type, member) = BuildCandidates();

        var candidates = SymbolNavigationEngine.BuildAmbiguousCandidates([type, member]);

        Assert.That(candidates, Has.Count.EqualTo(2));
        var typeCandidate = candidates.Single(c => c.Kind == "class");
        var memberCandidate = candidates.Single(c => c.Kind == "method");
        Assert.That(typeCandidate.ContainingType, Is.Empty);
        Assert.That(memberCandidate.ContainingType, Is.EqualTo("Widget"));
    }

    [Test]
    public void DescribeCandidateLocations_TopLevelType_OmitsInClauseAndNamespaceButMemberRendersInType()
    {
        var (type, member) = BuildCandidates();

        var text = SymbolNavigationEngine.DescribeCandidateLocations([type, member], excluded: [type, member]);

        var lines = text.Split('\n');
        var typeLine = lines.Single(l => l.StartsWith("  - class ", StringComparison.Ordinal));
        var memberLine = lines.Single(l => l.StartsWith("  - method ", StringComparison.Ordinal));
        Assert.That(typeLine, Does.Not.Contain(" in "));
        Assert.That(typeLine, Does.Contain(" at Widget.cs:"));
        Assert.That(memberLine, Does.Contain(" in Widget at Widget.cs:"));
        Assert.That(text, Does.Not.Contain("GitWorktree"));
        Assert.That(text, Does.Contain("(Widget, class)"));
        Assert.That(text, Does.Contain("(Widget.Run, method)"));
        Assert.That(text, Does.Not.Contain("?"));
    }
}
