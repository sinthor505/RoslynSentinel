using System.Diagnostics;
using System.Text.Json;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Telemetry;

namespace RoslynSentinel.Utilities.PlanStepRunner;

/// <summary>How the runner starts a step's child server and checks that its solution loaded.</summary>
public static class RunnerServerLaunch
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    // NOTE: pre-P1 worktree refs do not know --toolset (Q14); a step built from such a ref cannot start its child (accepted).
    /// <summary>
    /// The child server's command line: the step's worktree and solution, one tool-surface flag
    /// (--tools when <see cref="RunnerOptions.Tools"/> is set, else --toolset), and the step's log identity.
    /// </summary>
    public static IReadOnlyList<string> BuildServerArguments(
        RunnerOptions options,
        string worktreePath,
        string solutionPath,
        string stepDir,
        string runId,
        string stepId) =>
    [
        "--base-repo-dir=" + worktreePath,
        "--solution=" + solutionPath,
        options.Tools is null ? "--toolset=" + options.ToolSet : "--tools=" + options.Tools,
        // --testing puts ProjectDoc on docs/current/evals/ instead of docs/. Required here because
        // the worktree is a copy of this very repo, so the runner-specific plan files and the
        // production plans they mirror share basenames; without it ProjectDoc's basename
        // fallback silently answered with the production copy (run 20260910-013550-398 spent
        // all 60 turns implementing a plan it never asked for).
        "--testing",
        "--log-dir=" + stepDir,
        "--run-id=" + runId,
        "--step-id=" + stepId,
        .. ErrorPolicyWiring.ChildServerArgs(),
    ];

    /// <summary>
    /// Waits for the child's --solution load: <paramref name="call"/> lists the solution's projects and is
    /// repeated while it reports <see cref="FailureCode.SolutionLoadTimeout"/> and <paramref name="limit"/>
    /// has not passed. True only for a non-empty project list; a load that failed answers with an empty one.
    /// </summary>
    public static async Task<bool> WaitForProjectsAsync(
        Func<Task<CallToolResult>> call,
        TimeSpan limit,
        CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await call();
            var text = result.Content.OfType<TextContentBlock>().Select(c => c.Text).FirstInOrderOrDefault() ?? "";
            var (projectCount, errorCode) = ReadProjectListing(text);
            if (result.IsError != true && projectCount > 0)
            {
                return true;
            }

            if (errorCode != FailureCode.SolutionLoadTimeout || elapsed.Elapsed >= limit)
            {
                return false;
            }

            await Task.Delay(RetryDelay, cancellationToken);
        }
    }

    // A body that is not JSON (an SDK-level error text) has neither projects nor a code.
    private static (int ProjectCount, string? ErrorCode) ReadProjectListing(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(WireShapeConverter.ToDefaultShape(text));
            var body = document.RootElement;
            var projectCount = body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty(WireKeys.SuccessData, out var data)
                && data.ValueKind == JsonValueKind.Array
                    ? data.GetArrayLength()
                    : 0;
            return (projectCount, ResponseErrorCode.Read(body));
        }
        catch (JsonException)
        {
            return (0, null);
        }
    }
}
