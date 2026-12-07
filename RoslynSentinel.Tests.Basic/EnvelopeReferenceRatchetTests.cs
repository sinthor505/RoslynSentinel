using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for references to SentinelCallToolResult in the Services and Engines projects. Services and engines return DTOs
// and throw; the tool class builds the envelope. Counts identifier tokens only, so comments, doc crefs and string literals
// do not count. Counts are kept per file name in docs/known-envelope-references.txt.
[TestFixture]
[Category("Ratchet")]
public class EnvelopeReferenceRatchetTests
{
    private const string BaselineRelativePath = "docs/known-envelope-references.txt";
    private const string EnvelopeName = "SentinelCallToolResult";
    private const string FailureAdvice = "Services and engines return DTOs and throw; the tool class builds the envelope.";

    private static readonly string[] HeaderLines =
    {
        "# SentinelCallToolResult identifier tokens per source file in the Services and Engines projects.",
        "# Counted by EnvelopeReferenceRatchetTests: identifier tokens only, so comments, doc crefs and string literals do not count.",
        "# Growth fails: services and engines return DTOs and throw; the tool class builds the envelope. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# EnvelopeReferenceRatchetTests.SentinelCallToolResultReferences_NeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void SentinelCallToolResultReferences_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        Assert.That(counts, Is.Not.Empty, "The scan found no SentinelCallToolResult references; the scanner matches nothing.");
        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsAReturnType()
    {
        var root = Parse("namespace N { class C { SentinelCallToolResult Run() => null!; } }");

        Assert.That(CountIn(root), Is.EqualTo(1));
    }

    [Test]
    public void Scanner_IgnoresDocCrefsCommentsAndStringLiterals()
    {
        var root = Parse(
            "namespace N\n{\n"
            + "    /// <summary>See <see cref=\"SentinelCallToolResult\"/>.</summary>\n"
            + "    class C\n    {\n"
            + "        // SentinelCallToolResult in a comment\n"
            + "        string s = \"SentinelCallToolResult\";\n    }\n}\n");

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
        || dirName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal);

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantTokens().Count(token => token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == EnvelopeName);
}
