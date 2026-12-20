using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

/// <summary>
/// Tool-gap tests for the TODO/FIXME comment scan.
/// </summary>
[TestFixture]
public class ToolGapsTodoCommentTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private UsageQueryEngine _usageQueryEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _usageQueryEngine = TestEngines.UsageQueryEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // New: FindTodoFixmeComments
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    [Category("TodoCommentFinding")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_FindsTodoComment()
    {
        SetSource(
            "public class C { // TODO: fix this\n public void M() {} }",
            "C.cs");
        var findings = await _usageQueryEngine.ScanTodoCommentsAsync("C.cs");
        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings.Select(f => f.Kind), Is.EqualTo(new[] { "TODO" }));
    }

    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    [Category("TodoCommentFinding")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_FindsFixmeComment()
    {
        SetSource(
            "public class C { // FIXME: broken\n public void M() {} }",
            "C.cs");
        var findings = await _usageQueryEngine.ScanTodoCommentsAsync("C.cs");
        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings.Select(f => f.Kind), Is.EqualTo(new[] { "FIXME" }));
    }

    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_ReturnsEmpty_WhenNoKeywords()
    {
        SetSource(
            "public class C { // regular comment\n public void M() {} }",
            "C.cs");
        var findings = await _usageQueryEngine.ScanTodoCommentsAsync("C.cs");
        Assert.That(findings, Is.Empty);
    }
}
