using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

// ════════════════════════════════════════════════════════════════════════════════
// Named-lookup misses: these engine methods throw NotFoundException for a file,
// project, type or method that does not exist, instead of returning an empty result.
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
public class NamedLookupMissAnalysisTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ControlFlowEngine _controlFlowEngine = null!;
    private MetricsEngine _metricsEngine = null!;
    private UsageQueryEngine _usageQueryEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _controlFlowEngine = TestEngines.ControlFlowEngine(_workspaceManager);
        _metricsEngine = TestEngines.MetricsEngine(_workspaceManager);
        _usageQueryEngine = TestEngines.UsageQueryEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task ScanNonExhaustiveEnumSwitches_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _controlFlowEngine.ScanNonExhaustiveEnumSwitchesAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task AnalyzePathCoverage_MissingMethod_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo { public void Bar() {} }")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _controlFlowEngine.AnalyzePathCoverageAsync("Foo.cs", "Missing"));
    }

    [Test]
    public async Task GetSolutionMetrics_UnknownProject_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _metricsEngine.GetSolutionMetricsAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task AnalyzeTypeCohesion_MissingClass_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _metricsEngine.AnalyzeTypeCohesionAsync("Foo.cs", "Missing"));
    }

    [Test]
    public async Task FindTypesByAttribute_UnknownProject_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _usageQueryEngine.FindTypesByAttributeAsync("Obsolete", true, "NoSuchProject"));
    }

    [Test]
    public async Task ScanTodoComments_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(() => _usageQueryEngine.ScanTodoCommentsAsync("DoesNotExist.cs"));
    }
}
