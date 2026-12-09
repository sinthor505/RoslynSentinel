using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// RunTest hint text: an incomplete run caused by an adapter-rejected filter names a corrected RunTest filter instead of
/// the Build compile check (WorkspaceBuildTestService.IncompleteRunMessage), and a zero-match run carries the zero-match
/// hint as a TestRunHint fact on successData.Facts, not in otherData.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class RunTestIncompleteHintTests
{

    private static string RejectedFilterDetail() =>
        TestRunEngine.InvalidFilterDetail("FullyQualifiedName~", 1, string.Empty, TestRunEngine.InvalidFilterSignature + ": the filter expression is malformed.")!;

    [Test]
    public void IncompleteRunMessage_RejectedFilterDetail_NamesRunTestAndNoBuildHint()
    {
        var message = WorkspaceBuildTestService.IncompleteRunMessage(RejectedFilterDetail());

        Assert.That(message, Does.StartWith(TestRunEngine.InvalidFilterDetailPrefix));
        Assert.That(message, Does.Contain("Next: RunTest"));
        Assert.That(message, Does.Contain("FullyQualifiedName~ClassName"));
        Assert.That(message, Does.Not.Contain("Build"), "a rejected filter is not a compile problem");
    }

    [Test]
    public void IncompleteRunMessage_RejectedFilterInsideMultiProjectDetail_NamesRunTestAndNoBuildHint()
    {
        var combined = "One or more projects did not complete their run: Core.Tests: " + RejectedFilterDetail();

        var message = WorkspaceBuildTestService.IncompleteRunMessage(combined);

        Assert.That(message, Does.Contain("Next: RunTest"));
        Assert.That(message, Does.Not.Contain("Build"));
    }

    [TestCase("Test run timed out after 600 seconds.")]
    [TestCase(null)]
    public void IncompleteRunMessage_OtherDetail_KeepsTheQuickBuildHint(string? detail)
    {
        var message = WorkspaceBuildTestService.IncompleteRunMessage(detail);

        Assert.That(message, Does.Contain("Next: Build"));
        Assert.That(message, Does.Contain("quickBuild"));
        Assert.That(message, Does.Not.Contain("Next: RunTest"));
        Assert.That(message, Does.StartWith(detail ?? "Test run did not complete."));
    }

    [Test]
    [Category("OutOfProcess")] // starts a real dotnet test process; excluded from RunTest suite "fast", run with suite "full"
    public async Task RunTest_FilterMatchesZeroTests_ZeroMatchIsAFactOnTheResultNotOtherDataAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = TestTools.WorkspaceTools(workspaceManager);
        const string filter = "FullyQualifiedName~NoSuchTestNameAnywhere";

        var result = await workspaceTools.RunTestTool(reason: "test message", ToolScope.solution, filter: filter, timeoutSeconds: 120);

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        var runItems = (data.OtherData ?? []).Where(item => item.Source == OtherDataItem.Sources.RunTest).ToList();
        Assert.That(runItems, Is.Empty, "the zero-match fact is carried on Facts, not as a RunTest OtherData item");
        var hints = data.Facts.OfType<TestRunHint>().ToList();
        Assert.That(data.Facts, Has.Count.EqualTo(1), "the zero-match run reports exactly one fact");
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Key, Is.EqualTo(TestRunHintKey.ZeroMatchFastSuite));
        Assert.That(hints[0].Filter, Is.EqualTo(filter));
    }
}
