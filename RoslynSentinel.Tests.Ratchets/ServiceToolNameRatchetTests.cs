using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for code in RoslynSentinel.Services.* (non-test) that still names a tool: uses of ToolCallHint (a rendered tool call)
// and ActiveToolSurface (a callable check). Services report typed facts; RoslynSentinel.Rendering writes the next steps
// (plan_navigation_typed_facts, Q12). Counts are identifier uses in code, per file name; comments are not counted.
[TestFixture]
[Category("Ratchet")]
public class ServiceToolNameRatchetTests
{
    private const string BaselineRelativePath = "docs/known-service-tool-names.txt";
    private static readonly string[] Names = { "ToolCallHint", "ActiveToolSurface" };
    private const string FailureAdvice =
        "A service must not name a tool or take a callable check. Report a typed fact (IEngineHint) and let RoslynSentinel.Rendering "
        + "write the next step; see docs/current/references/reference_tool_response_pipeline.md.";

    private static readonly string[] HeaderLines =
    {
        "# Uses of ToolCallHint and ActiveToolSurface per source file in RoslynSentinel.Services.* (not the Tests projects).",
        "# Counted by ServiceToolNameRatchetTests: identifier uses in code; comments are not counted.",
        "# Growth fails: report a typed fact instead. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# ServiceToolNameRatchetTests.Uses_DoNotGrow.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void Uses_DoNotGrow()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsCodeUses()
    {
        var root = Parse(
            "class C\n{\n"
            + "    ActiveToolSurface _surface;\n"
            + "    void M()\n    {\n"
            + "        var a = new ToolCallHint(\"x\");\n    }\n}\n");

        Assert.That(CountIn(root), Is.EqualTo(2));
    }

    [Test]
    public void Scanner_IgnoresCommentsAndOtherNames()
    {
        var root = Parse(
            "class C\n{\n"
            + "    // ToolCallHint and ActiveToolSurface in a comment\n"
            + "    void M()\n    {\n"
            + "        var a = new TargetNotFoundHint();\n    }\n}\n");

        Assert.That(CountIn(root), Is.Zero);
    }

    private static SortedDictionary<string, int> ScanRepo(string repo)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in RepoSourceScan.ParseSources(repo, IncludeProject))
        {
            SourceCountBaseline.Tally(counts, Path.GetFileName(relativePath), CountIn(root));
        }

        return counts;
    }

    private static bool IncludeProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
        && !dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantNodes().OfType<IdentifierNameSyntax>().Count(identifier => Names.Contains(identifier.Identifier.ValueText));
}
