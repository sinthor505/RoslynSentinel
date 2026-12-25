using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Advanced.SubAgent;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// Scripted <see cref="ISubAgentHarness"/> for the sub-agent service tests: no child server, no process, no model.
/// Every call is appended to <see cref="CallOrder"/>, so a test can assert the order the service drove the harness in.
/// </summary>
public sealed class FakeSubAgentHarness : ISubAgentHarness
{
    /// <summary>The outcome a run returns unless a test overrides it.</summary>
    public static readonly SubAgentRunOutcome DefaultOutcome = new(
        Converged: true,
        StopReason: "Converged",
        TurnCount: 3,
        TranscriptPath: "TestRuns/SubAgent/fake-run/transcript.json",
        FinalMessage: "fake answer",
        FinalMessageIsFromReasoning: false,
        RepeatedFailureSignature: null);

    /// <summary>Returned by <see cref="CheckHostAsync"/>.</summary>
    public SubAgentHostCheck HostCheck { get; set; } = new("http://fake-host.invalid/v1", null);

    /// <summary>When set, <see cref="LaunchAsync"/> records the request and then throws this instance.</summary>
    public Exception? LaunchException { get; set; }

    /// <summary>When set, the session's <c>RunModelAsync</c> throws this instance.</summary>
    public Exception? RunException { get; set; }

    /// <summary>Log folder the session reports, relative to the scratch root.</summary>
    public string LogFolder { get; set; } = "TestRuns/SubAgent/fake-run";

    /// <summary>Outcome the session's <c>RunModelAsync</c> returns.</summary>
    public SubAgentRunOutcome Outcome { get; set; } = DefaultOutcome;

    /// <summary>Paths the session's <c>GetTouchedPaths</c> returns.</summary>
    public IReadOnlyList<string> TouchedPaths { get; set; } = ["src/A.cs"];

    /// <summary>Verification the session's <c>VerifyAsync</c> returns.</summary>
    public SubAgentVerification Verification { get; set; } = new(
        BuildSucceeded: true,
        BuildErrorCount: 0,
        TestPassedCount: 5,
        TestFailedCount: 0,
        FirstFailedTestName: null,
        Notes: []);

    /// <summary>Every harness and session call, in the order it happened.</summary>
    public List<string> CallOrder { get; } = [];

    /// <summary>Every launch request the service sent, including one whose launch then threw.</summary>
    public List<SubAgentLaunchRequest> Launches { get; } = [];

    /// <summary>Every model request the service sent to a session.</summary>
    public List<SubAgentModelRequest> ModelRequests { get; } = [];

    /// <summary>Sessions that were launched successfully.</summary>
    public List<FakeSubAgentSession> Sessions { get; } = [];

    /// <summary>The most recent launched session; null when no launch succeeded.</summary>
    public FakeSubAgentSession? Session => Sessions.Count == 0 ? null : Sessions[^1];

    /// <summary>How many launch requests the service sent.</summary>
    public int LaunchCount => Launches.Count;

    public Task<SubAgentHostCheck> CheckHostAsync(string? hostAlias, string model, CancellationToken cancellationToken)
    {
        CallOrder.Add(nameof(CheckHostAsync));
        return Task.FromResult(HostCheck);
    }

    public Task<ISubAgentSession> LaunchAsync(SubAgentLaunchRequest request, CancellationToken cancellationToken)
    {
        CallOrder.Add(nameof(LaunchAsync));
        Launches.Add(request);
        if (LaunchException is { } launchException)
        {
            return Task.FromException<ISubAgentSession>(launchException);
        }

        var session = new FakeSubAgentSession(this);
        Sessions.Add(session);
        return Task.FromResult<ISubAgentSession>(session);
    }

    /// <summary>A launched session. <see cref="Disposed"/> turns true once the service disposes it.</summary>
    public sealed class FakeSubAgentSession(FakeSubAgentHarness owner) : ISubAgentSession
    {
        public string LogFolder => owner.LogFolder;

        public bool Disposed { get; private set; }

        public Task<SubAgentRunOutcome> RunModelAsync(SubAgentModelRequest request, CancellationToken cancellationToken)
        {
            owner.CallOrder.Add(nameof(RunModelAsync));
            owner.ModelRequests.Add(request);
            if (owner.RunException is { } runException)
            {
                return Task.FromException<SubAgentRunOutcome>(runException);
            }

            return Task.FromResult(owner.Outcome);
        }

        public IReadOnlyList<string> GetTouchedPaths()
        {
            owner.CallOrder.Add(nameof(GetTouchedPaths));
            return owner.TouchedPaths;
        }

        public Task<SubAgentVerification> VerifyAsync(CancellationToken cancellationToken)
        {
            owner.CallOrder.Add(nameof(VerifyAsync));
            return Task.FromResult(owner.Verification);
        }

        public ValueTask DisposeAsync()
        {
            owner.CallOrder.Add(nameof(DisposeAsync));
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
