using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for references to ToolCallContext in the Common, Git, Engines, Services, Tools and Rendering projects (not
// Server.*). The server companion of OperationContext must not gain users below Server. Counts identifier tokens only,
// so comments, doc crefs and string literals do not count. The scanned name is a string literal, not nameof: the rename
// step would otherwise make the scan follow the new type name. Counts are kept per file name in
// docs/known-tool-call-context-references.txt, which is regenerated only at the end of the migration (plan D9).
[TestFixture]
[Category("Ratchet")]
public class ToolCallContextReferenceRatchetTests
{
    private const string BaselineRelativePath = "docs/known-tool-call-context-references.txt";
    private const string ContextName = "ToolCallContext";
    private const string FailureAdvice = "Read OperationContext; ToolCallContext is the server companion. Code below Server should not add a new ToolCallContext user.";

    private static readonly string[] HeaderLines =
    {
        "# ToolCallContext identifier tokens per source file in the Common, Git, Engines, Services, Tools and Rendering projects.",
        "# Counted by ToolCallContextReferenceRatchetTests: identifier tokens only, so comments, doc crefs and string literals do not count.",
        "# Growth fails: read OperationContext; ToolCallContext is the server companion. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# ToolCallContextReferenceRatchetTests.ToolCallContextReferences_NeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void ToolCallContextReferences_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo, out var parsedFiles);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        // The guard against a broken scan is that source files were parsed at all; an empty count is otherwise legitimate.
        Assert.That(parsedFiles, Is.GreaterThan(0), "The scan parsed no Common, Git, Engines, Services, Tools or Rendering source files.");
        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsATypeUse()
    {
        var root = Parse("namespace N { class C { ToolCallContext Run() => null!; } }");

        Assert.That(CountIn(root), Is.EqualTo(1));
    }

    [Test]
    public void Scanner_IgnoresDocCrefsCommentsAndStringLiterals()
    {
        var root = Parse(
            "namespace N\n{\n"
            + "    /// <summary>See <see cref=\"ToolCallContext\"/>.</summary>\n"
            + "    class C\n    {\n"
            + "        // ToolCallContext in a comment\n"
            + "        string s = \"ToolCallContext\";\n    }\n}\n");

        Assert.That(CountIn(root), Is.Zero);
    }

    // D12: AgentIdentityCapture is the only production caller of Set, and it builds a ToolCallContext. A base OperationContext built
    // in production would silently lose Response, the startup WireShape and the retry-call arguments.
    [Test]
    public void OnlyTheChokepointSetsTheContext_AndNoProductionCodeConstructsABaseContext()
    {
        const string ChokepointPath = "RoslynSentinel.Server.Advanced/AgentIdentityCapture.cs";
        const string BaseContextName = "OperationContext";

        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var sources = RepoSourceScan.ParseSources(repo, IsProductionProject);
        Assert.That(sources, Is.Not.Empty, "The scan parsed no production source files.");

        var setterFiles = sources
            .Where(source => source.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(IsContextSet))
            .Select(source => source.RelativePath)
            .ToList();
        var baseConstructionFiles = sources
            .Where(source => source.Root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(creation => TypeNameOf(creation.Type) == BaseContextName))
            .Select(source => source.RelativePath)
            .ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(setterFiles, Is.EquivalentTo(new[] { ChokepointPath }));
            Assert.That(baseConstructionFiles, Is.Empty);
        }
    }

    // Production projects are the RoslynSentinel.* folders except the test ones (Server.* included).
    private static bool IsProductionProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.", StringComparison.Ordinal)
        && !dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    // Matches OperationContext.Set(...) and ToolCallContext.Set(...), the inherited static on either type.
    private static bool IsContextSet(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Set" } access
        && access.Expression is IdentifierNameSyntax { Identifier.ValueText: "OperationContext" or "ToolCallContext" };

    private static string? TypeNameOf(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        _ => null,
    };

    private static SortedDictionary<string, int> ScanRepo(string repo, out int parsedFiles)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var sources = RepoSourceScan.ParseSources(repo, IncludeProject);
        parsedFiles = sources.Count;
        foreach (var (relativePath, root) in sources)
        {
            SourceCountBaseline.Tally(counts, Path.GetFileName(relativePath), CountIn(root));
        }

        return counts;
    }

    // Common, Git and Rendering are exact names (test projects share their prefixes); Engines, Services and Tools are prefix families.
    private static bool IncludeProject(string dirName) =>
        dirName is "RoslynSentinel.Common" or "RoslynSentinel.Git" or "RoslynSentinel.Rendering"
        || dirName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal)
        || dirName == "RoslynSentinel.SubAgent.Harness";

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantTokens().Count(token => token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == ContextName);
}
