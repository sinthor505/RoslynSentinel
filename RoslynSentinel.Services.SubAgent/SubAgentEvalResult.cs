using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.SubAgent;

/// <summary>
/// Structured outcome of one SubAgentEval call: did the dispatched model converge, and does what it
/// left in its worktree build and pass tests. Deliberately flat (counts, not the full Build/RunTest
/// payloads) so the result stays small; the full detail is in the transcript at
/// <see cref="TranscriptPath"/>.
/// </summary>
public sealed record SubAgentEvalResult : IOperationResult
{
    /// <summary>True only when the model stopped on its own within the caps. Says nothing about whether the task was done correctly.</summary>
    public required bool Converged { get; init; }

    /// <summary>The <c>AgentStopReason</c> the loop ended with, as text.</summary>
    public required string StopReason { get; init; }

    public required int TurnCount { get; init; }

    /// <summary>Whether the worktree compiled after the run. False when the build result could not be read (see <see cref="Notes"/>).</summary>
    public required bool BuildSucceeded { get; init; }

    public required int BuildErrorCount { get; init; }

    /// <summary>Zero, with a <see cref="Notes"/> entry, when tests were skipped because the build failed.</summary>
    public required int TestPassedCount { get; init; }

    public required int TestFailedCount { get; init; }

    /// <summary>Name of the first failed test from the post-run RunTest result; null when no test failed or the name could not be read.</summary>
    public string? FirstFailedTestName { get; init; }

    /// <summary>Every repo-relative path the model modified, deleted or added in its worktree.</summary>
    public required IReadOnlyList<string> TouchedPaths { get; init; }

    /// <summary>The model's last message, when the run did not converge. Null for a clean convergence.</summary>
    public string? FailureExcerpt { get; init; }

    /// <summary>The run's transcript.json, for a follow-up read. It outlives the (deleted) worktree.</summary>
    public required string TranscriptPath { get; init; }

    /// <summary>The tool+error signature the repeated-failure breaker tripped on, when it did.</summary>
    public string? RepeatedFailureSignature { get; init; }

    /// <summary>Caveats about how to read this result (a skipped test run, an unreadable build result).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Longest <see cref="FailureExcerpt"/> kept.</summary>
    public const int MaxFailureExcerptChars = 1500;

    /// <summary><see cref="IOperationResult.IsError"/>: true when the run did not converge, the build failed, or any test failed. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => !Converged || !BuildSucceeded || TestFailedCount > 0;

    /// <summary><see cref="IOperationResult.Status"/>: Failed when <see cref="IsError"/>, else Success. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => IsError ? ResultStatus.Failed : ResultStatus.Success;

    /// <summary><see cref="Code"/>: BuildFailed, TestRunFailed or NotConverged (non-convergence), in that order; null when not an error. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError
        ? (!BuildSucceeded ? FailureCode.BuildFailed : TestFailedCount > 0 ? FailureCode.TestRunFailed : FailureCode.NotConverged)
        : null;

    /// <summary><see cref="Message"/>: <see cref="FailureExcerpt"/> when set, else the first applicable of the build, test or convergence reason; null when not an error. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError
        ? FailureExcerpt
          ?? (!BuildSucceeded ? $"Build failed with {BuildErrorCount} error(s)"
              : TestFailedCount > 0 ? $"{TestFailedCount} test(s) failed"
              : $"Did not converge: {StopReason}")
        : null;

    /// <summary>
    /// Assembles the result from the model run, the worktree's verification and the paths the run changed.
    /// </summary>
    /// <param name="outcome">The finished model run.</param>
    /// <param name="verification">Build and test outcome of the run's worktree.</param>
    /// <param name="touchedPaths">The worktree's dirty paths, read before the verification ran.</param>
    public static SubAgentEvalResult From(
        SubAgentRunOutcome outcome, SubAgentVerification verification, IReadOnlyList<string> touchedPaths)
    {
        string? failureExcerpt = null;
        if (!outcome.Converged)
        {
            var lastContent = outcome.FinalMessage;
            failureExcerpt = lastContent.Length <= MaxFailureExcerptChars
                ? lastContent
                : lastContent[..MaxFailureExcerptChars] + "...";
        }

        return new SubAgentEvalResult
        {
            Converged = outcome.Converged,
            StopReason = outcome.StopReason,
            TurnCount = outcome.TurnCount,
            BuildSucceeded = verification.BuildSucceeded,
            BuildErrorCount = verification.BuildErrorCount,
            TestPassedCount = verification.TestPassedCount,
            TestFailedCount = verification.TestFailedCount,
            FirstFailedTestName = verification.FirstFailedTestName,
            TouchedPaths = touchedPaths,
            FailureExcerpt = failureExcerpt,
            TranscriptPath = outcome.TranscriptPath,
            RepeatedFailureSignature = outcome.RepeatedFailureSignature,
            Notes = verification.Notes,
        };
    }
}
