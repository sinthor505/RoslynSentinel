using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// RunTest hint: a zero-match run carries the zero-match hint as a TestRunHint fact on successData.Facts, not in otherData.
/// The incomplete-run and rejected-filter hints are TestRunHint facts too; TestRunHintRendererTests (Tests.Server) covers their rendering.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class RunTestIncompleteHintTests
{
    [Test]
    [Category("OutOfProcess")] // starts a real dotnet test process; excluded from RunTest suite "fast", run with suite "full"
    public async Task RunTest_FilterMatchesZeroTests_ZeroMatchIsAFactOnTheResultNotOtherDataAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);
        const string filter = "FullyQualifiedName~NoSuchTestNameAnywhere";

        var result = await workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, filter: filter, timeoutSeconds: 120);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (TestRunResult)result;
        var runItems = (data.OtherData ?? []).Where(item => item.Source == OtherDataItem.Sources.RunTest).ToList();
        Assert.That(runItems, Is.Empty, "the zero-match fact is carried on Facts, not as a RunTest OtherData item");
        var hints = data.Facts.OfType<TestRunHint>().ToList();
        Assert.That(data.Facts, Has.Count.EqualTo(1), "the zero-match run reports exactly one fact");
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Key, Is.EqualTo(TestRunHintKey.ZeroMatchFastSuite));
        Assert.That(hints[0].Filter, Is.EqualTo(filter));
    }
}
