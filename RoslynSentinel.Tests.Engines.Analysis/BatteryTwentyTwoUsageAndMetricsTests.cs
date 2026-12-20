// Battery #22 engine tests for MetricsEngine and UsageQueryEngine.
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

[TestFixture]
public class BatteryTwentyTwoUsageAndMetricsTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private MetricsEngine _metricsEngine = null!;
    private UsageQueryEngine _usageQueryEngine = null!;
    private static readonly string RichSource = Sources.RichOrderService;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _metricsEngine = TestEngines.MetricsEngine(_workspaceManager);
        _usageQueryEngine = TestEngines.UsageQueryEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- AnalyzeTypeCohesion (via MetricsEngine) ---
    [Test]
    [Category("MetricsEngine")] // sentinel:auto-category
    public async Task AnalyzeTypeCohesion_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _metricsEngine.AnalyzeTypeCohesionAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Count > 0);
    }

    // --- FindAllThrowSites (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindAllThrowSites_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _usageQueryEngine.ScanThrowSitesAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindTodoFixmeComments (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _usageQueryEngine.ScanTodoCommentsAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }
}
