using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for assignments to the delivery fields Paging, NextOffset and HasMoreData in the Services, Engines and Tools
// projects. Only the delivery layer and GetLargeResult set them on the response envelope. The scan is name based, so the
// baseline also records assignments to payload members of the same name. Counts are kept per file name in
// docs/known-transport-field-setters.txt.
[TestFixture]
[Category("Ratchet")]
public class TransportFieldSetterRatchetTests
{
    private const string BaselineRelativePath = "docs/known-transport-field-setters.txt";
    private const string FailureAdvice =
        "Only the delivery layer and GetLargeResult set Paging, NextOffset and HasMoreData on the response envelope; "
        + "services, engines and tools report such facts in the payload.";

    private static readonly string[] FieldNames = { "Paging", "NextOffset", "HasMoreData" };

    private static readonly string[] HeaderLines =
    {
        "# Assignments to Paging, NextOffset and HasMoreData per source file in the Services, Engines and Tools projects.",
        "# Counted by TransportFieldSetterRatchetTests: by member name, so payload members of the same name count too.",
        "# Growth fails: only the delivery layer and GetLargeResult set these on the response envelope. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# TransportFieldSetterRatchetTests.SettersNeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void SettersNeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        Assert.That(counts, Is.Not.Empty, "The scan found no assignments, not even GetLargeResult's; the scanner matches nothing.");
        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsInitializerAssignments()
    {
        var root = Parse(
            "namespace N { class C { object Run() => new R { Paging = null, NextOffset = 1, HasMoreData = true }; } }");

        Assert.That(CountIn(root), Is.EqualTo(3));
    }

    [Test]
    public void Scanner_CountsMemberAndWithExpressionAssignments()
    {
        var root = Parse(
            "namespace N { class C { void Run(R r) { r.HasMoreData = true; r.NextOffset ??= 2; var s = r with { Paging = null }; } } }");

        Assert.That(CountIn(root), Is.EqualTo(3));
    }

    [Test]
    public void Scanner_IgnoresComparisonsDeclarationsAndOtherNames()
    {
        var root = Parse(
            "namespace N\n{\n"
            + "    class C\n    {\n"
            + "        public bool HasMoreData { get; init; } = false;\n"
            + "        public int? NextOffset = null;\n"
            + "        // HasMoreData = true in a comment\n"
            + "        bool Run(R r)\n        {\n"
            + "            var nextOffset = 1;\n"
            + "            r.TotalItems = nextOffset;\n"
            + "            var text = \"Paging = 1\";\n"
            + "            return r.HasMoreData == true || r.NextOffset != nextOffset;\n"
            + "        }\n    }\n}\n");

        Assert.That(CountIn(root), Is.Zero);
    }

    private static SortedDictionary<string, int> ScanRepo(string repo)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in RepoSourceScan.ParseSources(repo, IncludeProject, includeServerControl: true))
        {
            SourceCountBaseline.Tally(counts, Path.GetFileName(relativePath), CountIn(root));
        }

        return counts;
    }

    private static bool IncludeProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal)
        || dirName == "RoslynSentinel.SubAgent.Harness";

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Count(assignment => FieldNames.Contains(AssignedName(assignment.Left)));

    // The simple name being assigned: "X = ..." (initializers, with-expressions, locals), "a.X = ..." or "a?.X = ...".
    private static string? AssignedName(ExpressionSyntax left) => left switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        _ => null,
    };
}
