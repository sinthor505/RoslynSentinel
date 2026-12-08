using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Engines.Basic;

// A top-level type has no containing type: its AmbiguousCandidate carries IsTopLevel and ContainingNamespace and
// no ContainingType (also on the wire); a member keeps its containing type and neither top-level field.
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
    public void BuildAmbiguousCandidates_TopLevelType_IsTopLevelWithNamespaceAndMemberKeepsItsType()
    {
        var (type, member) = BuildCandidates();

        var candidates = SymbolNavigationEngine.BuildAmbiguousCandidates([type, member]);

        Assert.That(candidates, Has.Count.EqualTo(2));
        var typeCandidate = candidates.Single(c => c.Kind == "class");
        var memberCandidate = candidates.Single(c => c.Kind == "method");
        Assert.That(typeCandidate.ContainingType, Is.Null);
        Assert.That(typeCandidate.IsTopLevel, Is.True);
        Assert.That(typeCandidate.ContainingNamespace, Is.EqualTo("GitWorktree"));
        Assert.That(memberCandidate.ContainingType, Is.EqualTo("Widget"));
        Assert.That(memberCandidate.IsTopLevel, Is.False);
        Assert.That(memberCandidate.ContainingNamespace, Is.Null);
    }

    [Test]
    public void StructuredDetail_TopLevelType_OmitsContainingTypeOnTheWire()
    {
        var (type, member) = BuildCandidates();
        var detail = ToolErrorDetail.ToStructuredDetail(SymbolNavigationEngine.BuildAmbiguousCandidates([type, member]))!;

        var json = JsonSerializer.SerializeToElement(detail, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        var typeJson = json.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "class");
        var memberJson = json.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "method");
        Assert.That(typeJson.TryGetProperty("containingType", out _), Is.False);
        Assert.That(typeJson.GetProperty("isTopLevel").GetBoolean(), Is.True);
        Assert.That(typeJson.GetProperty("containingNamespace").GetString(), Is.EqualTo("GitWorktree"));
        Assert.That(memberJson.GetProperty("containingType").GetString(), Is.EqualTo("Widget"));
        Assert.That(memberJson.TryGetProperty("isTopLevel", out _), Is.False);
        Assert.That(memberJson.TryGetProperty("containingNamespace", out _), Is.False);
    }

    [Test]
    public void DescribeCandidateLocations_TopLevelType_NamesItsNamespace()
    {
        var (type, member) = BuildCandidates();

        var text = SymbolNavigationEngine.DescribeCandidateLocations([type, member]);

        Assert.That(text, Does.Contain("GitWorktree"));
    }
}
