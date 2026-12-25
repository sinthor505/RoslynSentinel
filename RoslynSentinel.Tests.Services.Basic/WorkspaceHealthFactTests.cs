using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class WorkspaceHealthFactTests
{
    private FakeWorkspaceManager _workspaceManager = null!;
    private WorkspaceHealthMiscService _workspaceHealthMisc = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceHealthMisc = TestTools.WorkspaceHealthMiscService(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- AnalyzerRules refusals carry the action=list retry fact ---

    [Test]
    [Category("WorkspaceHealthMiscImpl")]
    public async Task AnalyzerRules_UpdateUnknownRuleName_ThrowsWithListRetryFact()
    {
        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
            await _workspaceHealthMisc.AnalyzerRules(new ToolCallReason("test message"), AnalyzerRulesAction.update,
                enabled: [new("NoSuchRule", false)]));

        var retry = ex.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["action"], Is.EqualTo("list"));
        Assert.That(retry.Remove, Does.Contain("enabled"));
    }

    [Test]
    [Category("WorkspaceHealthMiscImpl")]
    public async Task AnalyzerRules_GetWithoutNames_ThrowsWithListRetryFact()
    {
        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
            await _workspaceHealthMisc.AnalyzerRules(new ToolCallReason("test message"), AnalyzerRulesAction.get));

        var retry = ex.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["action"], Is.EqualTo("list"));
        Assert.That(retry.Remove, Does.Contain("names"));
    }

    // --- GetWorkspaceHealthAsync reload hint ---

    [Test]
    [Category("WorkspaceHealthMiscImpl")]
    public async Task GetWorkspaceHealth_StaleDocuments_ReportsReloadHintWithSolutionPath()
    {
        _workspaceManager.StaleDocumentCount = 1;
        _workspaceManager.SolutionPath = "C:/fake/Stale.slnx";
        SetSource("public class C {}", "Test.cs");

        var result = await _workspaceHealthMisc.GetWorkspaceHealthAsync();

        var reload = result.Facts.OfType<WorkspaceReloadHint>().Single();
        Assert.That(reload.SolutionPath, Is.EqualTo("C:/fake/Stale.slnx"));
    }

    [Test]
    [Category("WorkspaceHealthMiscImpl")]
    public async Task GetWorkspaceHealth_NoStaleDocuments_HasNoReloadHint()
    {
        _workspaceManager.SolutionPath = "C:/fake/Stale.slnx";
        SetSource("public class C {}", "Test.cs");

        var result = await _workspaceHealthMisc.GetWorkspaceHealthAsync();

        Assert.That(result.Facts.OfType<WorkspaceReloadHint>(), Is.Empty);
    }
}
