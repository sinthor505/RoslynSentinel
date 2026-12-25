using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

using NUnit.Framework;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

// plan_resolver_write_residue Step 11 (T12): a targetSymbol docCommentId declared at several distinct source locations is
// ambiguous, while one file linked into two projects is one declaration and converts once.
[TestFixture]
public class NamedArgumentsDuplicateIdTests
{
    private const string TargetSymbol = "M:Ns.C.M(System.Int32,System.Int32)";

    // One declaration of Ns.C.M and one call site to it, in a single file.
    private const string DeclarationAndCaller = "namespace Ns { public class C { public static void M(int a, int b) { } } public static class Caller { public static void Run() { C.M(1, 2); } } }";

    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup() => _workspaceManager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    [Test]
    public async Task TwoDistinctDeclarations_TargetSymbol_IsAmbiguousAndConvertsNothing()
    {
        // Two independent projects, each with its own file declaring the same Ns.C.M and a caller.
        var pathA = Path.Combine(Path.GetTempPath(), "NamedArgsDistinctProjA", "A.cs");
        var pathB = Path.Combine(Path.GetTempPath(), "NamedArgsDistinctProjB", "B.cs");
        var solution = BuildSolution(("ProjA", pathA, DeclarationAndCaller), ("ProjB", pathB, DeclarationAndCaller));
        _workspaceManager.SetTestSolution(solution);
        var engine = new NamedArgumentsEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => engine.ConvertAsync(NamedArgumentsScope.solution, null, TargetSymbol, new NamedArgumentsOptions(), CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task SameFileInTwoProjects_TargetSymbol_ConvertsTheFileOnce()
    {
        // One file path linked into two projects: a single declaration, so the call converts and the file is rewritten once.
        var sharedPath = Path.Combine(Path.GetTempPath(), "NamedArgsLinkedFile", "Shared.cs");
        var solution = BuildSolution(("ProjA", sharedPath, DeclarationAndCaller), ("ProjB", sharedPath, DeclarationAndCaller));
        _workspaceManager.SetTestSolution(solution);
        var engine = new NamedArgumentsEngine(_workspaceManager);

        var outcome = await engine.ConvertAsync(NamedArgumentsScope.solution, null, TargetSymbol, new NamedArgumentsOptions(), CancellationToken.None);

        Assert.That(outcome.Changes, Has.Count.EqualTo(1));
        Assert.That(outcome.Changes.Values.Single(), Does.Contain("C.M(a: 1, b: 2)"));
    }

    [Test]
    public async Task SingleDeclaration_TargetSymbol_ConvertsTheCallSite()
    {
        // Guard: one project, one declaration, behaviour unchanged.
        var path = Path.Combine(Path.GetTempPath(), "NamedArgsSingleDeclaration", "Single.cs");
        var solution = BuildSolution(("TestProj", path, DeclarationAndCaller));
        _workspaceManager.SetTestSolution(solution);
        var engine = new NamedArgumentsEngine(_workspaceManager);

        var outcome = await engine.ConvertAsync(NamedArgumentsScope.solution, null, TargetSymbol, new NamedArgumentsOptions(), CancellationToken.None);

        Assert.That(outcome.Changes, Has.Count.EqualTo(1));
        Assert.That(outcome.Changes.Values.Single(), Does.Contain("C.M(a: 1, b: 2)"));
    }

    // Builds one solution with a project per distinct Project name; a FilePath may repeat across projects (linked file).
    private static Solution BuildSolution(params (string Project, string FilePath, string Text)[] documents)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        var projectIds = new Dictionary<string, ProjectId>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (projectIds.ContainsKey(document.Project))
            {
                continue;
            }

            var projectId = ProjectId.CreateNewId(document.Project);
            projectIds[document.Project] = projectId;
            var projectInfo = ProjectInfo.Create(projectId, VersionStamp.Create(), document.Project, document.Project, LanguageNames.CSharp,
                compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
                metadataReferences: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) });
            solution = solution.AddProject(projectInfo);
        }

        foreach (var document in documents)
        {
            solution = solution.AddDocument(DocumentId.CreateNewId(projectIds[document.Project]), Path.GetFileName(document.FilePath), SourceText.From(document.Text), filePath: document.FilePath);
        }

        return solution;
    }
}
