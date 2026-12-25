using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Advanced.SubAgent;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// SubAgentService against a scripted <see cref="FakeSubAgentHarness"/>: the failed-run fact, the outcome mapping
/// and the host check that runs before any launch. No process, git or model is started.
/// </summary>
[TestFixture]
public class SubAgentServiceTests
{
    [Test]
    public async Task UnexpectedFailure_CarriesRunFact_AndNoDetail()
    {
        var thrown = new InvalidOperationException("model host returned no models");
        var harness = new FakeSubAgentHarness { RunException = thrown, LogFolder = "TestRuns/SubAgent/run-1" };
        using var ws = NewWorkspace();
        var service = new SubAgentService(ws, harness, NullLogger.Instance);

        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(async () => await Dispatch(service));

        ErrorAssert.Is(ex, FailureCode.Exception);
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Detail, Is.Null);
            Assert.That(ex.StructuredDetail, Is.Null);
            Assert.That(ex.InnerException, Is.SameAs(thrown));
            Assert.That(ex.Message, Is.EqualTo(ToolErrorDetail.ToErrorMessage(thrown, "SubAgent")));
            Assert.That(ex.Facts, Has.Count.EqualTo(1));
        });

        var hint = ex!.Facts.OfType<SubAgentRunFailedHint>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(hint.RunId, Is.EqualTo(harness.Launches[0].RunId));
            Assert.That(hint.LogFolder, Is.EqualTo(harness.Session!.LogFolder));
        });
    }

    [Test]
    public async Task LaunchThrows_FactHasNoLogFolder()
    {
        var thrown = new InvalidOperationException("worktree could not be created");
        var harness = new FakeSubAgentHarness { LaunchException = thrown };
        using var ws = NewWorkspace();
        var service = new SubAgentService(ws, harness, NullLogger.Instance);

        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(async () => await Dispatch(service));

        ErrorAssert.Is(ex, FailureCode.Exception);
        Assert.That(ex!.InnerException, Is.SameAs(thrown));
        var hint = ex.Facts.OfType<SubAgentRunFailedHint>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(hint.RunId, Is.EqualTo(harness.Launches[0].RunId));
            Assert.That(hint.LogFolder, Is.Null);
        });
    }

    [Test]
    public async Task Success_MapsOutcomeToResult()
    {
        var outcome = new SubAgentRunOutcome(
            Converged: true,
            StopReason: "Converged",
            TurnCount: 4,
            TranscriptPath: "TestRuns/SubAgent/run-2/transcript.json",
            FinalMessage: "the answer",
            FinalMessageIsFromReasoning: false,
            RepeatedFailureSignature: null);
        var harness = new FakeSubAgentHarness { Outcome = outcome };
        using var ws = NewWorkspace();
        var service = new SubAgentService(ws, harness, NullLogger.Instance);

        var result = await Dispatch(service);

        Assert.Multiple(() =>
        {
            Assert.That(result.Output, Is.EqualTo(outcome.FinalMessage));
            Assert.That(result.Converged, Is.EqualTo(outcome.Converged));
            Assert.That(result.StopReason, Is.EqualTo(outcome.StopReason));
            Assert.That(result.TurnCount, Is.EqualTo(outcome.TurnCount));
            Assert.That(result.TranscriptPath, Is.EqualTo(outcome.TranscriptPath));
            Assert.That(harness.Session!.Disposed, Is.True);
        });
    }

    [Test]
    public async Task HostCheckFails_NothingIsLaunched()
    {
        var harness = new FakeSubAgentHarness
        {
            HostCheck = new SubAgentHostCheck("", new ResultError(FailureCode.InvalidArgument, "host is not reachable")),
        };
        using var ws = NewWorkspace();
        var service = new SubAgentService(ws, harness, NullLogger.Instance);

        var ex = await Assert.CatchAsync<SentinelException>(async () => await Dispatch(service));

        ErrorAssert.Is(ex, FailureCode.InvalidArgument);
        Assert.That(harness.LaunchCount, Is.Zero);
    }

    [TestCase("", false)]
    [TestCase("reasoning text only", true)]
    public async Task EmptyOrReasoningFinalMessage_AddsCaution(string finalMessage, bool fromReasoning)
    {
        var harness = new FakeSubAgentHarness
        {
            Outcome = FakeSubAgentHarness.DefaultOutcome with
            {
                FinalMessage = finalMessage,
                FinalMessageIsFromReasoning = fromReasoning,
            },
        };
        using var ws = NewWorkspace();
        var service = new SubAgentService(ws, harness, NullLogger.Instance);

        var result = await Dispatch(service);

        Assert.That(result.OtherData, Has.Count.EqualTo(1));
        Assert.That(result.OtherData![0].Severity, Is.EqualTo(FindingSeverity.Caution));
    }

    private static FakeWorkspaceManager NewWorkspace()
    {
        var ws = FakeWorkspaceManager.ReadWrite();
        ws.SolutionPath = "C:/fake/RoslynSentinel.sln";
        return ws;
    }

    private static Task<SubAgentResult> Dispatch(SubAgentService service) =>
        service.SubAgent(
            new ToolCallReason("unit test"), "do the task", "fake-model", 1000, null, null,
            SubAgentResponseFormat.Text, true, null, "", CancellationToken.None);
}
