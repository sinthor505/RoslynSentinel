using RoslynSentinel.AgentLoop;
using RoslynSentinel.Services.SubAgent;
using RoslynSentinel.SubAgent.Harness;

namespace RoslynSentinel.Tests.Harness;

/// <summary>Builds a <see cref="SubAgentEvalResult"/> from a synthetic agent run and raw child tool results.</summary>
public static class SubAgentEvalFromRun
{
    /// <summary>
    /// Assembles the result from the agent run and the child server's post-run snapshots.
    /// </summary>
    public static SubAgentEvalResult Build(
        AgentRunResult run, string? buildResultJson, string? testResultJson, IReadOnlyList<string> touchedPaths) =>
        SubAgentEvalResult.From(
            new SubAgentRunOutcome(
                run.Converged, run.StopReason.ToString(), run.TurnCount, run.TranscriptPath, run.Transcript.FinalMessage(),
                run.Transcript.FinalMessageIsFromReasoning(), run.RepeatedFailure?.Signature),
            SubAgentSnapshotReader.Read(buildResultJson, testResultJson),
            touchedPaths);
}
