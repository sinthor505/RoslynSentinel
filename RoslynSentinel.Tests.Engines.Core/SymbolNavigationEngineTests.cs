// Battery #13 -> CodeGenerationEngine / ControlFlowEngine / SymbolNavigationEngine
// CodeGenerationEngine is sync/JSON-only (no workspace needed for its primary methods).
using Microsoft.Extensions.Logging.Abstractions;

using System.IO;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Core;

[TestFixture]
[Category("ReadonlyFieldCandidate")] // sentinel:auto-category
[Category("SymbolNavigationEngine")] // sentinel:auto-category
public class SymbolNavigationEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    [Test]
    public async Task FindReadonlyFieldCandidates_NonReadonlyPrivateField_ReportsIt()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Service.cs", "public class Service { private int _count = 0; }")]);
        _workspaceManager.SetTestSolution(solution);
        var candidates = await _engine.FindReadonlyFieldCandidatesAsync("Service.cs");
        Assert.That(candidates.Candidates.Any(c => c.FieldName == "_count"), Is.True, "Non-readonly private field should be reported as readonly candidate");
    }

    [Test]
    public async Task FindReadonlyFieldCandidates_ReadonlyField_ReturnsEmpty()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Service.cs", "public class Service { private readonly int _count = 0; }")]);
        _workspaceManager.SetTestSolution(solution);
        var candidates = await _engine.FindReadonlyFieldCandidatesAsync("Service.cs");
        Assert.That(candidates.Candidates.Any(c => c.FieldName == "_count"), Is.False, "Already-readonly field should NOT be reported");
    }

    [Test]
    public async Task FindReadonlyFieldCandidates_UnknownFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Service.cs", "public class Service { }")]);
        _workspaceManager.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FindReadonlyFieldCandidatesAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task LocateSymbol_PartialTypeOverThreeFiles_ReturnsOneCandidate()
    {
        // A partial type is declared in three files; the engine must return one candidate for it,
        // the declaration in the file that sorts first by ordinal path ("Alpha.cs"), not in the first-declared "Zeta.cs".
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [
            ("Zeta.cs", "public partial class Widget { public int Z; }"),
            ("Mid.cs", "public partial class Widget { public int M; }"),
            ("Alpha.cs", "public partial class Widget { public int A; }")]);
        _workspaceManager.SetTestSolution(solution);
        var results = (await _engine.LocateSymbolAsync("Widget")).Matches;
        Assert.That(results.Count, Is.EqualTo(1), "A partial type must yield exactly one candidate");
        Assert.That(results[0].FilePath, Is.EqualTo("Alpha.cs"), "The candidate must be the ordinal-first declaring file");
    }

    [Test]
    public async Task LocateSymbol_TwoDistinctSameNameTypes_ReturnsTwoCandidates()
    {
        // Same simple name in two namespaces are two symbols; each keeps its own candidate.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [
            ("A.cs", "namespace NsA { public class Shared { } }"),
            ("B.cs", "namespace NsB { public class Shared { } }")]);
        _workspaceManager.SetTestSolution(solution);
        var results = (await _engine.LocateSymbolAsync("Shared")).Matches;
        Assert.That(results.Count, Is.EqualTo(2), "Two distinct same-name types must yield two candidates");
        Assert.That(results.Select(r => r.FilePath).OrderBy(p => p, StringComparer.Ordinal).ToList(),
            Is.EqualTo(new List<string> { "A.cs", "B.cs" }), "Each candidate must come from its own declaring file");
    }

    [Test]
    public async Task LocateSymbol_PartialTypeWithScopedFilePath_ReturnsTheScopedPartFile()
    {
        // With a scoped filePath, the scope filter runs before the pick, so the one candidate is the scoped part.
        var root = Path.Combine(Path.GetTempPath(), "SymbolNavigationPartialScope");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(root, "TestProj.csproj"), [
            ("Zeta.cs", "public partial class Widget { public int Z; }", Path.Combine(root, "Zeta.cs")),
            ("Mid.cs", "public partial class Widget { public int M; }", Path.Combine(root, "Mid.cs")),
            ("Alpha.cs", "public partial class Widget { public int A; }", Path.Combine(root, "Alpha.cs"))]);
        _workspaceManager.SetTestSolution(solution);
        var scope = new FilePathWrapper(Path.Combine(root, "Mid.cs"), "", validated: true);
        var results = (await _engine.LocateSymbolAsync("Widget", filePath: scope)).Matches;
        Assert.That(results.Count, Is.EqualTo(1), "A scoped partial type must yield exactly one candidate");
        Assert.That(results[0].FilePath, Is.EqualTo(Path.Combine(root, "Mid.cs")), "The candidate must be the scoped part file");
    }

    [Test]
    public async Task FindDeclarationUsages_WithoutCallers_LeavesCallersNull()
    {
        // "Not searched" (null) must stay distinct from "searched, none found" (empty).
        const string source = "public class Service { public void Run() { } public void Use() { Run(); } }";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Service.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var declarationSpan = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Run").Span;

        var notSearched = await _engine.FindDeclarationUsagesAsync("Service.cs", declarationSpan, includeCallers: false);
        var searched = await _engine.FindDeclarationUsagesAsync("Service.cs", declarationSpan);

        Assert.That(notSearched.Callers, Is.Null, "Callers must be null when they were not searched");
        Assert.That(searched.Callers, Has.Count.EqualTo(1), "The default searches callers and finds the one call");
    }
}
