using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>Opens and checks the sub-agent child server a sub-agent run talks to.</summary>
public interface ISubAgentHarness
{
    /// <summary>Checks that the host for the given model is reachable and returns its base URL.</summary>
    Task<SubAgentHostCheck> CheckHostAsync(string? hostAlias, string model, CancellationToken cancellationToken);

    /// <summary>Launches a child server session for one sub-agent run.</summary>
    Task<ISubAgentSession> LaunchAsync(SubAgentLaunchRequest request, CancellationToken cancellationToken);
}

/// <summary>One launched sub-agent run: runs the model, reports touched paths and verifies the result.</summary>
public interface ISubAgentSession : IAsyncDisposable
{
    /// <summary>Absolute path of the directory the run writes its logs to.</summary>
    string LogDirectory { get; }

    /// <summary>Log folder relative to the scratch root, with forward slashes.</summary>
    string LogFolder { get; }

    /// <summary>Runs the model against the launched child server until it stops.</summary>
    Task<SubAgentRunOutcome> RunModelAsync(SubAgentModelRequest request, CancellationToken cancellationToken);

    /// <summary>Paths the run changed, as reported by the child server.</summary>
    IReadOnlyList<string> GetTouchedPaths();

    /// <summary>Builds and tests the run's worktree and reports the outcome.</summary>
    Task<SubAgentVerification> VerifyAsync(CancellationToken cancellationToken);
}

/// <summary>Which of the two system prompts a sub-agent run uses. The harness owns the two system prompts.</summary>
public enum SubAgentPromptKind
{
    GeneralTask,
    Coding,
}

/// <summary>Result of a host check. <c>Error</c> is set when the host is not usable.</summary>
public record SubAgentHostCheck(string BaseUrl, [property: JsonIgnore] ResultError? Error);

/// <summary>Input for launching a sub-agent child server session.</summary>
public record SubAgentLaunchRequest(string SolutionPath, string RunId, string BaseBranch, string Model, bool DisposeWorktree);

/// <summary>Input for one model run. <c>UserPrompt</c> is the complete user message.</summary>
public record SubAgentModelRequest(
    SubAgentPromptKind PromptKind,
    string UserPrompt,
    string Model,
    string BaseUrl,
    int MaxTokensPerTurn,
    int TurnCap,
    int WallClockCapMinutes);

/// <summary>Outcome of one model run.</summary>
public record SubAgentRunOutcome(
    bool Converged,
    string StopReason,
    int TurnCount,
    string TranscriptPath,
    string FinalMessage,
    bool FinalMessageIsFromReasoning,
    string? RepeatedFailureSignature);

/// <summary>Build and test outcome of a sub-agent run's worktree.</summary>
public record SubAgentVerification(
    bool BuildSucceeded,
    int BuildErrorCount,
    int TestPassedCount,
    int TestFailedCount,
    string? FirstFailedTestName,
    IReadOnlyList<string> Notes);
