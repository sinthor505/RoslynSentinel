using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Services.Basic;

// SearchService refuses a missing query and misplaced parameters before it touches the workspace, so the
// FakeWorkspaceManager (no solution loaded) is enough for the refusal cases; the routing case loads a one-file solution.
// Mode behaviour beyond the payload type is covered at tool level by SearchModeTests, BatteryTwentyTests and
// SearchRetryProbeTests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")] // sentinel:auto-category
public class SearchServiceTests
{
    private static SearchService Build(FakeWorkspaceManager manager)
    {
        var readNav = TestTools.WorkspaceReadNavigationService(manager);
        var navigationEngine = TestTools.Create<SymbolNavigationEngine>(manager);
        var navigation = new SymbolNavigationService(navigationEngine, TestTools.Create<ImpactAnalyzer>(manager), manager, NullLogger<SymbolNavigationService>.Instance);
        var relationship = TestTools.SymbolRelationshipService(TestTools.Create<DiscoveryEngine>(manager), navigationEngine, manager);
        return new SearchService(readNav, navigation, relationship);
    }

    // Each case is refused with the InvalidArgument code before any workspace access: a mode that needs a query gets
    // none, or a parameter the mode ignores is supplied (filePath in text mode, fileGlob in references mode).
    [TestCase(SearchMode.text, null, null, null)]
    [TestCase(SearchMode.symbol, "  ", null, null)]
    [TestCase(SearchMode.references, null, null, null)]
    [TestCase(SearchMode.callers, null, null, null)]
    [TestCase(SearchMode.implementations, null, null, null)]
    [TestCase(SearchMode.attribute, null, null, null)]
    [TestCase(SearchMode.text, "TODO", "Foo.cs", null)]
    [TestCase(SearchMode.references, "Run", null, "MyProj/**/*.cs")]
    public async Task Search_RefusesMissingQueryAndMisplacedParameters(SearchMode mode, string? query, string? filePath, string? fileGlob)
    {
        using var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        var service = Build(workspaceManager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(() => service.Search(
            "refusal", mode, query, fileGlob, maxResults: 200, symbolKind: SymbolKindFilter.any, containerName: null, containingNamespace: null,
            projectName: null, exactMatch: true, filePath: filePath, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false,
            hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase(SearchMode.text, "Target", null, typeof(TextSearchResult))]
    [TestCase(SearchMode.symbol, "ProbeCaller", null, typeof(SymbolSearchResult))]
    [TestCase(SearchMode.references, "Target", "IProbe", typeof(ReferencesSearchResult))]
    [TestCase(SearchMode.callers, "Target", "IProbe", typeof(CallersSearchResult))]
    [TestCase(SearchMode.implementations, "Target", "IProbe", typeof(ImplementationsSearchResult))]
    [TestCase(SearchMode.attribute, "ProbeMarker", null, typeof(SymbolRelationshipsResult))]
    [TestCase(SearchMode.@class, "ProbeCaller", null, typeof(SymbolListResult))]
    public async Task Search_RoutesEachModeToItsService(SearchMode mode, string query, string? containerName, Type payloadType)
    {
        const string source =
            "public interface IProbe { void Target(); }\n" +
            "public class ProbeImpl : IProbe { public void Target() { } }\n" +
            "public class ProbeCaller { public void Invoke(IProbe probe) { probe.Target(); } }\n" +
            "public sealed class ProbeMarkerAttribute : System.Attribute { }\n" +
            "[ProbeMarker] public class MarkedProbe { }\n";
        var root = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "SearchServiceFixture");
        using var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "ProbeProj", Path.Combine(root, "ProbeProj.csproj"), [("Probe.cs", source, Path.Combine(root, "Probe.cs"))]));
        var service = Build(workspaceManager);

        var payload = await service.Search(
            "routing", mode, query, fileGlob: null, maxResults: 200, symbolKind: SymbolKindFilter.any, containerName: containerName, containingNamespace: null,
            projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false,
            hasAttribute: null, contextLines: 0, ct: default);

        Assert.That(payload, Is.InstanceOf(payloadType));
    }

    // AppA and AppB both declare Dup.Entry, so its ID alone is ambiguous; everything else is declared once.
    private static FakeWorkspaceManager DocCommentIdWorkspace(out string root)
    {
        const string source =
            "public interface IProbe { void Target(); }\n" +
            "public class ProbeImpl : IProbe { public void Target() { } public void Over() { } public void Over(int count) { } }\n" +
            "public class ProbeCaller {\n" +
            "  public void Invoke(IProbe probe) { probe.Target(); }\n" +
            "  public void Make() { var made = new ProbeImpl();\n" +
            "    made.Over(1);\n" +
            "    made.Over(2); } }\n";
        const string duplicate = "namespace Dup { public static class Entry { public static void Go() { } public static void Start() { Go(); } } }\n";
        root = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "SearchServiceDocIdFixture");
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolution(
            root,
            new TestProjectSpec("AppA", [], [new TestSourceFile("Probe.cs", source), new TestSourceFile("Entry.cs", duplicate)]),
            new TestProjectSpec("AppB", [], [new TestSourceFile("Entry.cs", duplicate)])));
        return workspaceManager;
    }

    private static Task<object> SearchById(FakeWorkspaceManager manager, SearchMode mode, string id, string? filePath = null, string? containerName = null)
        => Build(manager).Search(
            "id query", mode, id, fileGlob: null, maxResults: 200, symbolKind: SymbolKindFilter.any, containerName: containerName, containingNamespace: null,
            projectName: null, exactMatch: true, filePath: filePath, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false,
            hasAttribute: null, contextLines: 0, ct: default);

    // The ID picks one overload and one member of an interface family; a type ID counts its construction sites.
    [TestCase("M:ProbeImpl.Over(System.Int32)", 2)]
    [TestCase("M:ProbeImpl.Over", 0)]
    [TestCase("M:IProbe.Target", 1)]
    [TestCase("M:ProbeImpl.Target", 0)]
    [TestCase("T:ProbeImpl", 1)]
    public async Task Search_UsageModes_DocCommentId_CountsOnlyThatDeclaration(string id, int expected)
    {
        using var workspaceManager = DocCommentIdWorkspace(out _);

        var references = (ReferencesSearchResult)await SearchById(workspaceManager, SearchMode.references, id);
        var callers = (CallersSearchResult)await SearchById(workspaceManager, SearchMode.callers, id);

        Assert.That(references.Callers, Has.Count.EqualTo(expected));
        Assert.That(callers.Callers, Has.Count.EqualTo(expected));
    }

    [Test]
    public async Task Search_Implementations_DocCommentId_FindsTheImplementation()
    {
        using var workspaceManager = DocCommentIdWorkspace(out _);

        var payload = (ImplementationsSearchResult)await SearchById(workspaceManager, SearchMode.implementations, "M:IProbe.Target");

        Assert.That(payload.Implementations, Has.Count.EqualTo(1));
    }

    [TestCase(SearchMode.references)]
    [TestCase(SearchMode.implementations)]
    public async Task Search_UsageModes_UnknownDocCommentId_IsNotFoundWithTheRealIdAsRetry(SearchMode mode)
    {
        const string failedId = "M:ProbeImpl.Over(System.String)";
        using var workspaceManager = DocCommentIdWorkspace(out _);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => SearchById(workspaceManager, mode, failedId));

        var corrected = ex!.Facts.OfType<RetryTargetHint>().Where(hint => hint.FailedValue == failedId).Select(hint => hint.CorrectedValue);
        Assert.That(corrected, Has.Some.StartsWith("M:ProbeImpl.Over"));
    }

    [Test]
    public async Task Search_References_DocCommentIdDeclaredInTwoProjects_IsAmbiguousUntilAFileIsNamed()
    {
        using var workspaceManager = DocCommentIdWorkspace(out var root);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => SearchById(workspaceManager, SearchMode.references, "M:Dup.Entry.Go"));
        var pinned = (ReferencesSearchResult)await SearchById(workspaceManager, SearchMode.references, "M:Dup.Entry.Go", filePath: Path.Combine(root, "AppB", "Entry.cs"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
        Assert.That(pinned.Callers.Select(caller => caller.FilePath), Is.EqualTo(new[] { Path.Combine(root, "AppB", "Entry.cs") }));
    }

    // An input that contradicts the ID is refused, never ignored.
    [Test]
    public async Task Search_References_DocCommentIdWithContradictingInput_IsNotFoundWithTheDeclarationAsCandidate()
    {
        using var workspaceManager = DocCommentIdWorkspace(out var root);

        var wrongFile = await Assert.ThrowsAsync<NotFoundException>(() => SearchById(workspaceManager, SearchMode.references, "M:IProbe.Target", filePath: Path.Combine(root, "AppB", "Entry.cs")));
        var wrongContainer = await Assert.ThrowsAsync<NotFoundException>(() => SearchById(workspaceManager, SearchMode.references, "M:IProbe.Target", containerName: "ProbeImpl"));

        Assert.That(wrongFile!.Candidates, Has.Count.EqualTo(1));
        Assert.That(wrongContainer!.Candidates, Has.Count.EqualTo(1));
    }

    // With no solution loaded no retry can be verified, so the refusal reports the misplaced input for removal only.
    [Test]
    public async Task Search_MisplacedFilePath_ReportsRemovalWhenNoRetryIsVerified()
    {
        using var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        var service = Build(workspaceManager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(() => service.Search(
            "refusal", SearchMode.text, "TODO", fileGlob: null, maxResults: 200, symbolKind: SymbolKindFilter.any, containerName: null, containingNamespace: null,
            projectName: null, exactMatch: true, filePath: "Foo.cs", contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false,
            hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var removal = ex.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(removal.Remove, Does.Contain("filePath"));
        Assert.That(removal.Set, Is.Empty);
        Assert.That(removal.FirstHit, Is.Null);
    }
}
