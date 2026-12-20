using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for code in RoslynSentinel.Engines.*, RoslynSentinel.Common and RoslynSentinel.Git that still names a tool: uses of
// ToolCallHint (a rendered tool call) and ActiveToolSurface or isToolActive/isCallable (callable checks). Engines report typed
// facts; RoslynSentinel.Rendering writes the next steps (plan_edit_validation_and_file_edits_typed_facts, step 16). Counts are
// identifier uses in code plus parameters named isToolActive or isCallable, per file name; comments are not counted. Other
// Func<string, bool> parameters are not counted: unrelated predicates are not tool names.
[TestFixture]
[Category("Ratchet")]
public class EngineToolNameRatchetTests
{
    private const string BaselineRelativePath = "docs/known-engine-tool-names.txt";
    private static readonly string[] Names = { "ToolCallHint", "ActiveToolSurface", "isToolActive", "isCallable" };
    private static readonly string[] ParameterNames = { "isToolActive", "isCallable" };
    private const string FailureAdvice =
        "An engine, Common or Git must not name a tool or take a callable check. Report a typed fact (IEngineHint) and let "
        + "RoslynSentinel.Rendering write the next step; see docs/current/references/reference_tool_response_pipeline.md.";

    private static readonly string[] HeaderLines =
    {
        "# Uses of ToolCallHint, ActiveToolSurface, isToolActive and isCallable per source file in RoslynSentinel.Engines.*,",
        "# RoslynSentinel.Common and RoslynSentinel.Git.",
        "# Counted by EngineToolNameRatchetTests: identifier uses in code, plus parameters named isToolActive or isCallable;",
        "# comments are not counted.",
        "# Growth fails: report a typed fact instead. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# EngineToolNameRatchetTests.Uses_DoNotGrow.",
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
    public void Scanner_CountsCallableParametersAndTheirUses()
    {
        var root = Parse(
            "class C\n{\n"
            + "    bool M(Func<string, bool> isToolActive, Func<string, bool> isCallable) =>\n"
            + "        isToolActive(\"x\") && isCallable(\"y\");\n}\n");

        Assert.That(CountIn(root), Is.EqualTo(4));
    }

    [Test]
    public void Scanner_IgnoresCommentsAndOtherNames()
    {
        var root = Parse(
            "class C\n{\n"
            + "    // ToolCallHint, ActiveToolSurface and isCallable in a comment\n"
            + "    bool M(Func<string, bool> isDeclared)\n    {\n"
            + "        var a = new TargetNotFoundHint();\n        return isDeclared(\"x\");\n    }\n}\n");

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
        dirName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || dirName is "RoslynSentinel.Common" or "RoslynSentinel.Git";

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantNodes().OfType<IdentifierNameSyntax>().Count(identifier => Names.Contains(identifier.Identifier.ValueText))
        + root.DescendantNodes().OfType<ParameterSyntax>().Count(parameter => ParameterNames.Contains(parameter.Identifier.ValueText));
}
