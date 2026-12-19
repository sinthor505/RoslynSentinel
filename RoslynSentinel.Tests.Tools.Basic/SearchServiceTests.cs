using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Tools.Basic;

// SearchService refuses a missing query and misplaced parameters before it touches the workspace, so the
// FakeWorkspaceManager (no solution loaded) is enough for the refusal cases. The per-mode routing and payload types
// stay covered at tool level by SearchModeTests, BatteryTwentyTests and SearchRetryProbeTests (ContosoOrdersInMemory,
// internal to this project).
// TODO: add Search_RoutesEachModeToItsService (payload type per mode) once the FakeWorkspaceManager can serve a loaded solution to this fixture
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
