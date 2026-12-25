using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Advanced.SubAgent;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// SubAgentEvalService against a scripted <see cref="FakeSubAgentHarness"/>: the read-before-verify order, the
/// result mapping and the failed-run fact. No process, git or model is started.
/// </summary>
[TestFixture]
public class SubAgentEvalServiceTests
{
    [Test]
    public async Task TouchedPaths_AreReadBeforeVerify()
    {
        var harness = new FakeSubAgentHarness { TouchedPaths = ["src/A.cs"] };
        using var ws = NewWorkspace();
        var service = new SubAgentEvalService(ws, harness, NullLogger.Instance);

        await Evaluate(service);

        Assert.That(harness.CallOrder, Is.EqualTo(new[]
        {
            "CheckHostAsync", "LaunchAsync", "RunModelAsync", "GetTouchedPaths", "VerifyAsync", "DisposeAsync",
        }));
    }

    [Test]
    public async Task Result_CombinesOutcomeAndVerification()
    {
        var outcome = FakeSubAgentHarness.DefaultOutcome with { Converged = true, TranscriptPath = "TestRuns/SubAgent/run-3/transcript.json" };
        var verification = new SubAgentVerification(
            BuildSucceeded: true,
            BuildErrorCount: 0,
            TestPassedCount: 7,
            TestFailedCount: 2,
            FirstFailedTestName: "Some.Namespace.SomeTests.Fails",
            Notes: []);
        var harness = new FakeSubAgentHarness
        {
            Outcome = outcome,
            Verification = verification,
            TouchedPaths = ["src/A.cs", "src/B.cs"],
        };
        using var ws = NewWorkspace();
        var service = new SubAgentEvalService(ws, harness, NullLogger.Instance);

        var result = await Evaluate(service);

        Assert.Multiple(() =>
        {
            Assert.That(result.Converged, Is.EqualTo(outcome.Converged));
            Assert.That(result.TranscriptPath, Is.EqualTo(outcome.TranscriptPath));
            Assert.That(result.BuildSucceeded, Is.True);
            Assert.That(result.TestPassedCount, Is.EqualTo(7));
            Assert.That(result.TestFailedCount, Is.EqualTo(2));
            Assert.That(result.FirstFailedTestName, Is.EqualTo(verification.FirstFailedTestName));
            Assert.That(result.TouchedPaths, Is.EqualTo(new[] { "src/A.cs", "src/B.cs" }));
            Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        });
    }

    [Test]
    public async Task RunThrows_SessionIsDisposed()
    {
        var thrown = new InvalidOperationException("model host returned no models");
        var harness = new FakeSubAgentHarness { RunException = thrown, LogFolder = "TestRuns/SubAgent/run-4" };
        using var ws = NewWorkspace();
        var service = new SubAgentEvalService(ws, harness, NullLogger.Instance);

        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(async () => await Evaluate(service));

        ErrorAssert.Is(ex, FailureCode.Exception);
        Assert.That(harness.Session!.Disposed, Is.True);
        var hint = ex!.Facts.OfType<SubAgentRunFailedHint>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(hint.RunId, Is.EqualTo(harness.Launches[0].RunId));
            Assert.That(hint.LogFolder, Is.EqualTo(harness.Session.LogFolder));
        });
    }

    private static FakeWorkspaceManager NewWorkspace()
    {
        var ws = FakeWorkspaceManager.ReadWrite();
        ws.SolutionPath = "C:/fake/RoslynSentinel.sln";
        return ws;
    }

    private static Task<SubAgentEvalResult> Evaluate(SubAgentEvalService service) =>
        service.SubAgentEval(
            new ToolCallReason("unit test"), "make the change", "fake-model", 1000, null, null, null,
            true, null, "", CancellationToken.None);
}
