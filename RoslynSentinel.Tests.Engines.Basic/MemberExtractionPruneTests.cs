using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The prune step of ExtractClassWithForwarders: after the listed methods are forwarded, private members that only the
/// moved code used are removed iteratively, while members already unreferenced before the call and members still in use
/// are kept. Pruning a pruned solution again changes nothing.
/// </summary>
[TestFixture]
public class MemberExtractionPruneTests
{
    private const string ToolSource =
        "namespace N;\n\n" +
        "public class Tool\n" +
        "{\n" +
        "    private int _usedOnlyByRun;\n" +
        "    private int _usedByHelper;\n" +
        "    private int _usedByStaying;\n" +
        "    private int _preexistingDead;\n" +
        "\n" +
        "    public Tool(int a, int b, int c, int d)\n" +
        "    {\n" +
        "        _usedOnlyByRun = a;\n" +
        "        _usedByHelper = b;\n" +
        "        _usedByStaying = c;\n" +
        "        _preexistingDead = d;\n" +
        "    }\n" +
        "\n" +
        "    public string Run() => Helper() + _usedOnlyByRun + Limit;\n" +
        "\n" +
        "    private string Helper() => _usedByHelper.ToString();\n" +
        "\n" +
        "    private const int Limit = 3;\n" +
        "\n" +
        "    public int Staying() => _usedByStaying;\n" +
        "\n" +
        "    private void NeverCalled() { }\n" +
        "}\n";

    // CrefOnly is used by Run's code and named only by Staying's doc comment; CodeRef is also used by the staying Other.
    private const string CrefSource =
        "namespace N;\n\n" +
        "public class Tool\n" +
        "{\n" +
        "    /// <summary>Gives one; see <see cref=\"CrefOnly\"/> and <see cref=\"CodeRef\"/>.</summary>\n" +
        "    public int Staying() => 1;\n" +
        "\n" +
        "    public int Run() => CrefOnly() + CodeRef();\n" +
        "\n" +
        "    public int Other() => CodeRef();\n" +
        "\n" +
        "    private int CrefOnly() => 1;\n" +
        "\n" +
        "    private int CodeRef() => 2;\n" +
        "}\n";

    [Test]
    public async Task Prune_RemovesOnlyMembersUnreferencedByThisCall()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", ToolSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var tool = await FindTypeAsync(s0, "N.Tool", ct);
        var sentinel = ExtractionSolutionOps.NewSentinelName("Tool", new HashSet<string>());
        var s1 = await ExtractionSolutionOps.RenameTypeAsync(s0, tool, sentinel, ct);
        var sentinelType = await FindTypeAsync(s1, "N." + sentinel, ct);
        var docId = s1.GetDocument(sentinelType.Locations[0].SourceTree)!.Id;

        var baseline = await ExtractionSolutionOps.FindUnreferencedMembersAsync(s1, new[] { docId }, ct);
        Assert.That(baseline.Any(id => id.EndsWith("._preexistingDead", StringComparison.Ordinal)), Is.True,
            "the pre-existing dead field should be in the baseline");
        Assert.That(baseline.Any(id => id.EndsWith(".NeverCalled", StringComparison.Ordinal)), Is.True,
            "the pre-existing dead method should be in the baseline");

        var s3 = await ExtractionSolutionOps.ForwardMethodsAsync(s1, docId, sentinel, new[] { "Run" }, "ToolImpl", "_impl", "\n", ct);
        var s4 = await ExtractionSolutionOps.PruneAsync(s3, new[] { docId }, baseline, ct);

        var cls = await SentinelClassAsync(s4, docId, sentinel, ct);
        Assert.That(DeclaredNames(cls), Is.EquivalentTo(new[] { "_usedByStaying", "_preexistingDead", "_impl", "Staying", "Run", "NeverCalled" }));

        var ctor = cls.Members.OfType<ConstructorDeclarationSyntax>().Single();
        Assert.That(ctor.ParameterList.Parameters.Select(p => p.Identifier.Text).ToList(), Is.EqualTo(new[] { "a", "b", "c", "d" }));
        var assigned = ctor.Body!.Statements.OfType<ExpressionStatementSyntax>()
            .Select(s => s.Expression).OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Left.ToString()).ToList();
        Assert.That(assigned, Is.EquivalentTo(new[] { "_usedByStaying", "_preexistingDead", "_impl" }));

        var run = cls.Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Run");
        Assert.That(run.ExpressionBody, Is.Not.Null, "Run should be a forwarder");

        var remaining = await ExtractionSolutionOps.FindUnreferencedMembersAsync(s4, new[] { docId }, ct);
        Assert.That(remaining.Except(baseline), Is.Empty);

        var pruneAgain = await ExtractionSolutionOps.PruneAsync(s4, new[] { docId }, baseline, ct);
        var textBefore = await s4.GetDocument(docId)!.GetTextAsync(ct);
        var textAfter = await pruneAgain.GetDocument(docId)!.GetTextAsync(ct);
        Assert.That(textAfter.ToString(), Is.EqualTo(textBefore.ToString()));
    }

    [Test]
    public async Task Prune_IgnoresDocumentationCommentReferences()
    {
        using var workspace = InMemoryWorkspace.Create(("Tool.cs", CrefSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var tool = await FindTypeAsync(s0, "N.Tool", ct);
        var sentinel = ExtractionSolutionOps.NewSentinelName("Tool", new HashSet<string>());
        var s1 = await ExtractionSolutionOps.RenameTypeAsync(s0, tool, sentinel, ct);
        var sentinelType = await FindTypeAsync(s1, "N." + sentinel, ct);
        var docId = s1.GetDocument(sentinelType.Locations[0].SourceTree)!.Id;

        var baseline = await ExtractionSolutionOps.FindUnreferencedMembersAsync(s1, new[] { docId }, ct);
        var s3 = await ExtractionSolutionOps.ForwardMethodsAsync(s1, docId, sentinel, new[] { "Run" }, "ToolImpl", "_impl", "\n", ct);
        var s4 = await ExtractionSolutionOps.PruneAsync(s3, new[] { docId }, baseline, ct);

        var cls = await SentinelClassAsync(s4, docId, sentinel, ct);
        var names = DeclaredNames(cls);
        Assert.That(names, Does.Not.Contain("CrefOnly"), "a private method named only by a cref is pruned");
        Assert.That(names, Does.Contain("CodeRef"), "a private method with a code reference is kept");
    }

    private static async Task<ClassDeclarationSyntax> SentinelClassAsync(Solution solution, DocumentId docId, string sentinel, CancellationToken ct)
    {
        var root = (await solution.GetDocument(docId)!.GetSyntaxRootAsync(ct))!;
        return root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == sentinel);
    }

    private static HashSet<string> DeclaredNames(ClassDeclarationSyntax cls)
    {
        var fields = cls.Members.OfType<FieldDeclarationSyntax>()
            .SelectMany(f => f.Declaration.Variables)
            .Select(v => v.Identifier.Text);
        var methods = cls.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text);
        return fields.Concat(methods).ToHashSet();
    }

    private static async Task<INamedTypeSymbol> FindTypeAsync(Solution solution, string metadataName, CancellationToken ct)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        return compilation!.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the solution.");
    }
}
