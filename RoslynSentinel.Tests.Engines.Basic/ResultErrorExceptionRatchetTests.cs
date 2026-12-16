using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for new ResultErrorException(...) in the product projects (RoslynSentinel.* except the test projects). The remaining
// uses carry errors passed on from another call's result; they only shrink until plan_exception_taxonomy Phase 5 removes them.
// Counts explicit object creations only: a target-typed new(...) has no type name in the syntax tree, so it is not counted.
// Counts are kept per file name in docs/known-result-error-exceptions.txt. The count is not checked for emptiness: at the end
// of Phase 5 the baseline has no entries, and the scanner unit tests below guard against a scan that matches nothing.
[TestFixture]
[Category("Ratchet")]
public class ResultErrorExceptionRatchetTests
{
    private const string BaselineRelativePath = "docs/known-result-error-exceptions.txt";
    private const string TypeName = "ResultErrorException";
    private const string FailureAdvice =
        "Convert the new throw to a typed family exception (a SentinelException subtype from RoslynSentinel.Common.ErrorVocabulary, "
        + "e.g. NotFoundException or EditRefusedException) instead of new ResultErrorException. Only an error passed on from another "
        + "call's result may remain, and then only until Phase 5 of plan_exception_taxonomy.";

    private static readonly string[] HeaderLines =
    {
        "# ResultErrorException object creations per source file in the product projects (not the Tests projects).",
        "# Counted by ResultErrorExceptionRatchetTests: explicit new ResultErrorException(...) only; target-typed new(...) is not counted.",
        "# Growth fails: convert the new throw to a typed family exception, not new ResultErrorException. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# ResultErrorExceptionRatchetTests.Uses_DoNotGrow.",
        "# Remaining after plan_exception_taxonomy (Phase 5.3): converts inside Phase 5 with each engine area",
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
    public void Scanner_CountsExplicitCreation_IncludingNamespaceQualified()
    {
        var root = Parse(
            "class C\n{\n"
            + "    void M()\n    {\n"
            + "        var a = new ResultErrorException(error);\n"
            + "        var b = new Acme.Common.ResultErrorException(error);\n    }\n}\n");

        Assert.That(CountIn(root), Is.EqualTo(2));
    }

    [Test]
    public void Scanner_IgnoresOtherTypesCommentsAndTargetTypedNew()
    {
        var root = Parse(
            "class C\n{\n"
            + "    // new ResultErrorException(error) in a comment\n"
            + "    void M()\n    {\n"
            + "        var a = new ResultError(code, text);\n"
            + "        ResultErrorException t = new(error);\n"
            + "        var b = new NotFoundException(text);\n    }\n}\n");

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
        root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Count(IsResultErrorCreation);

    private static bool IsResultErrorCreation(ObjectCreationExpressionSyntax creation) =>
        LastIdentifier(creation.Type) == TypeName;

    // The type's last identifier: "ResultErrorException" in both "ResultErrorException" and "Acme.Common.ResultErrorException".
    private static string LastIdentifier(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        _ => string.Empty,
    };
}
