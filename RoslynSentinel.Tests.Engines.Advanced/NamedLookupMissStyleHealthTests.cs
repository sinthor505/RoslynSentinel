using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class NamedLookupMissStyleHealthTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private CodeStyleEngine _codeStyleEngine = null!;
    private CodeStyleAnalysisEngine _codeStyleAnalysisEngine = null!;
    private HealthOrchestrationEngine _healthEngine = null!;
    private CommentingEngine _commentingEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") });
        _workspaceManager.SetTestSolution(solution);

        _codeStyleEngine = new CodeStyleEngine(_workspaceManager, new SentinelConfiguration());
        _codeStyleAnalysisEngine = new CodeStyleAnalysisEngine(_workspaceManager);

        var provider = Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        _healthEngine = provider.GetRequiredService<HealthOrchestrationEngine>();

        var refactoringEngine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
        _commentingEngine = new CommentingEngine(_workspaceManager, refactoringEngine, new FakeLlmClient());
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task FindUseFrozenCollectionsAsync_MissingFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _codeStyleEngine.FindUseFrozenCollectionsAsync(filePath: "DoesNotExist.cs"));
    }

    [Test]
    public async Task FindMutablePublicCollectionPropertiesAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _codeStyleAnalysisEngine.FindMutablePublicCollectionPropertiesAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task GenerateComprehensiveHealthReportAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _healthEngine.GenerateComprehensiveHealthReportAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task GenerateComprehensiveHealthReportAsync_MissingFilePath_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _healthEngine.GenerateComprehensiveHealthReportAsync(filePath: "DoesNotExist.cs"));
    }

    [Test]
    public async Task FindStaleMembersAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _commentingEngine.FindStaleMembersAsync(ToolScope.project, "NoSuchProject", null));
    }
}
