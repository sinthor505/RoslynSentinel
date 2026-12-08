using ModelContextProtocol.Client;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Seeding steps of a resume sample: the resume fault call(s) run on the fresh fixture and the turn number of an authored turn.
/// Shared by the live scenario fixture and the model-free tests.
/// </summary>
internal static class ResumeSeeding
{
    /// <summary>
    /// Turn number for the next authored turn appended to a seed. An empty seed (authored-only scenario) starts at turn 1;
    /// otherwise the authored turn follows the last seeded turn.
    /// </summary>
    internal static int NextSeedTurnNumber(IReadOnlyList<RoslynSentinel.Common.AgentLoop.AgentTranscriptTurn> seed) =>
        seed.Count == 0 ? 1 : seed[^1].TurnNumber + 1;

    // Runs the ONE resume fault call on the fresh fixture; its result is never added to the seeded turns.
    internal static async Task<(bool IsError, string ResultText, string ArgumentsJson)> ApplyResumeFaultAsync(
        McpClient client,
        ScenarioDefinition scenario,
        string solutionDirectory,
        CancellationToken cancellationToken)
    {
        var arguments = scenario.ResumeFaultArguments!.Replace("{SOLUTION}", solutionDirectory.Replace('\\', '/'));
        var (resultText, isError) = await TranscriptReplayHelper.ReplayToolCallAsync(client, scenario.ResumeFaultTool!, arguments, cancellationToken);
        return (isError, resultText, arguments);
    }

    // Runs the primary resume fault call, then each ResumeFaultExtraCalls entry in order, on the fresh fixture. Returns one entry per
    // executed call, each with its REAL result text and IsError. Null or empty extras = only the primary call. The caller uses this for
    // seeded faults only; extras are never run for an unseeded fault.
    internal static async Task<IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultText, bool IsError)>> ApplyResumeFaultCallsAsync(
        McpClient client,
        ScenarioDefinition scenario,
        string solutionDirectory,
        CancellationToken cancellationToken)
    {
        var executed = new List<(string ToolName, string ArgumentsJson, string ResultText, bool IsError)>();
        var (primaryIsError, primaryText, primaryArguments) = await ApplyResumeFaultAsync(client, scenario, solutionDirectory, cancellationToken);
        executed.Add((scenario.ResumeFaultTool!, primaryArguments, primaryText, primaryIsError));

        if (scenario.ResumeFaultExtraCalls is not null)
        {
            foreach (var (tool, rawArguments) in scenario.ResumeFaultExtraCalls)
            {
                var arguments = rawArguments.Replace("{SOLUTION}", solutionDirectory.Replace('\\', '/'));
                var (resultText, isError) = await TranscriptReplayHelper.ReplayToolCallAsync(client, tool, arguments, cancellationToken);
                executed.Add((tool, arguments, resultText, isError));
            }
        }

        return executed;
    }
}
