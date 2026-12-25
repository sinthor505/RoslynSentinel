using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Tests.Engines.Core;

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

        var candidates = UsageTargetResolver.BuildAmbiguousCandidates([type, member]);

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
    public void StructuredDetail_Rows_OmitTheDescriptiveFieldsOnTheWire()
    {
        var (type, member) = BuildCandidates();
        var detail = ToolErrorDetail.ToStructuredDetail(UsageTargetResolver.BuildAmbiguousCandidates([type, member]))!;

        var json = JsonSerializer.SerializeToElement(detail, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        foreach (var row in json.EnumerateArray())
        {
            Assert.That(row.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(nameof(AmbiguousCandidate.ContainingType)), out _), Is.False);
            Assert.That(row.TryGetProperty("isTopLevel", out _), Is.False);
            Assert.That(row.TryGetProperty("containingNamespace", out _), Is.False);
            Assert.That(row.GetProperty("symbol").GetString(), Does.StartWith("GitWorktree.Widget"));
        }
    }

    [Test]
    public void DescribeCandidateLocations_TopLevelType_NamesItsNamespace()
    {
        var (type, member) = BuildCandidates();

        var text = SymbolNavigationEngine.DescribeCandidateLocations([type, member]);

        Assert.That(text, Does.Contain("GitWorktree"));
    }
}
