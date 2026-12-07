using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for ToolErrorCode.Exception uses in the product projects (RoslynSentinel.* except the test projects). The generic
// code hides the cause of a failure, so a new use needs a specific code instead. Counts member-access expressions only, so
// comments, doc crefs and other codes do not count; a namespace-qualified receiver counts too. Counts are kept per file name
// in docs/known-exception-code-uses.txt.
[TestFixture]
[Category("Ratchet")]
public class ExceptionCodeUseRatchetTests
{
    private const string BaselineRelativePath = "docs/known-exception-code-uses.txt";
    private const string ReceiverName = "ToolErrorCode";
    private const string ExceptionName = "Exception";
    private const string FailureAdvice = "Use a specific ToolErrorCode, adding one if the failure has none.";

    private static readonly string[] HeaderLines =
    {
        "# ToolErrorCode.Exception member-access uses per source file in the product projects (not the Tests projects).",
        "# Counted by ExceptionCodeUseRatchetTests: member-access expressions only, so comments and doc crefs do not count.",
        "# Growth fails: use a specific ToolErrorCode, adding one if the failure has none. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# ExceptionCodeUseRatchetTests.ExceptionCodeUses_NeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void ExceptionCodeUses_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        Assert.That(counts, Is.Not.Empty, "The scan found no ToolErrorCode.Exception uses; the scanner matches nothing.");
        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsExceptionMemberAccess_IncludingNamespaceQualified()
    {
        var root = Parse(
            "class C\n{\n"
            + "    void M()\n    {\n"
            + "        var a = ToolErrorCode.Exception;\n"
            + "        var b = Acme.Tools.ToolErrorCode.Exception;\n    }\n}\n");

        Assert.That(CountIn(root), Is.EqualTo(2));
    }

    [Test]
    public void Scanner_IgnoresOtherCodesCommentsAndDocCrefs()
    {
        var root = Parse(
            "/// <see cref=\"ToolErrorCode.Exception\"/>\n"
            + "class C\n{\n"
            + "    // ToolErrorCode.Exception in a comment\n"
            + "    void M()\n    {\n"
            + "        var a = ToolErrorCode.NotFound;\n    }\n}\n");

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
        dirName.StartsWith("RoslynSentinel.", StringComparison.Ordinal)
        && !dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Count(IsExceptionCodeUse);

    private static bool IsExceptionCodeUse(MemberAccessExpressionSyntax access) =>
        access.Name.Identifier.ValueText == ExceptionName && LastIdentifier(access.Expression) == ReceiverName;

    // The receiver's last identifier: "ToolErrorCode" in both "ToolErrorCode" and "Acme.Tools.ToolErrorCode".
    private static string LastIdentifier(ExpressionSyntax receiver) => receiver switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => string.Empty,
    };
}
