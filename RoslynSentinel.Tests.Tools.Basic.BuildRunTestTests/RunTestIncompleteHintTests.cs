using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// RunTest hint text: an incomplete run caused by an adapter-rejected filter names a corrected RunTest filter instead of
/// the Build compile check (WorkspaceBuildTestService.IncompleteRunMessage), and a zero-match run carries the zero-match
/// hint once, in StatusMessage, not again in successData.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class RunTestIncompleteHintTests
{
    // The status headline repeats the hint's first sentence, so this marker is the hint's second sentence.
    private const string ZeroMatchMarker = "Confirm the test name exists with";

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
    public async Task RunTest_FilterMatchesZeroTests_ZeroMatchHintAppearsOnceAcrossStatusAndSuccessDataAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        var workspaceTools = TestTools.WorkspaceTools(workspaceManager);

        var result = await workspaceTools.RunTestTool(reason: "test message", ToolScope.solution, filter: "FullyQualifiedName~NoSuchTestNameAnywhere", timeoutSeconds: 120);

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var statusMessage = result.StatusMessage ?? string.Empty;
        var serialized = JsonSerializer.Serialize(result.SuccessData);
        var occurrences = CountOccurrences(statusMessage, ZeroMatchMarker) + CountOccurrences(serialized, ZeroMatchMarker);
        Assert.That(occurrences, Is.EqualTo(1), $"status: {statusMessage}");
        Assert.That(statusMessage, Does.Contain(ZeroMatchMarker), "the hint lives in StatusMessage");
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
