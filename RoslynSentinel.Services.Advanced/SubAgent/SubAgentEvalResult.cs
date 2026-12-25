using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;

using System.Text.Json;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Services.Advanced.SubAgent;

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

    // TODO: move ResolveOffloadedResult to SubAgentSnapshotReader when the reader leaves Services.* (phase 6f step 5)
    /// <summary>
    /// A child tool result over the inline-size threshold (a full-solution Build or RunTest easily
    /// is) arrives as a pointer, not data: either <c>largeResult.resultId</c> (a typed result) or
    /// <c>offloaded</c> + <c>resultId</c> (the generic backstop). The child wrote the payload to a
    /// <c>.roslynsentinel/largeresults</c> file under its solution root; this finds that file by id and
    /// returns an envelope text with an inline <c>successData</c>, so <see cref="SubAgentSnapshotReader.Read"/> can parse it
    /// exactly as it parses an inline result. Returns <paramref name="toolText"/> unchanged when it is
    /// not a pointer, or when the file is missing or unreadable - the caller then reports the result as
    /// unreadable rather than guessing.
    /// </summary>
    /// <param name="toolText">Raw text of the child tool result, or null.</param>
    /// <param name="allowedRoot">The child worktree. The pointer's <c>solutionRoot</c> is used only when inside it.</param>
    public static string? ResolveOffloadedResult(string? toolText, string allowedRoot)
    {
        if (toolText is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(toolText);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return toolText;
            }

            string? resultId = null;
            if (TryGetPropertyIgnoreCase(root, WireKeys.LargeResult, out var large) && large.ValueKind == JsonValueKind.Object)
            {
                resultId = ReadString(large, "resultId");
            }
            else if (TryGetPropertyIgnoreCase(root, "offloaded", out var offloaded) && offloaded.ValueKind == JsonValueKind.True)
            {
                resultId = ReadString(root, "resultId");
            }

            // Letters and digits only: the id goes into a file search pattern.
            if (string.IsNullOrEmpty(resultId) || !resultId.All(char.IsAsciiLetterOrDigit))
            {
                return toolText;
            }

            var directory = Path.Combine(ResultStoreRoot(root, allowedRoot), ".roslynsentinel", "largeresults");
            var file = Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, $"largeresult_*_{resultId}.json").FirstInOrderOrDefault()
                : null;
            if (file is null)
            {
                return toolText;
            }

            using var fileDocument = JsonDocument.Parse(File.ReadAllText(file));
            if (!TryGetPropertyIgnoreCase(fileDocument.RootElement, "data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return toolText;
            }

            // An Envelope file (the result marshaller's store) holds the full wire envelope, successData or errorData:
            // return it whole, never wrapped as a payload.
            if (TryGetPropertyIgnoreCase(fileDocument.RootElement, "type", out var wrapperType) &&
                wrapperType.ValueKind == JsonValueKind.String &&
                string.Equals(wrapperType.GetString(), nameof(ResultWrapperType.Envelope), StringComparison.OrdinalIgnoreCase))
            {
                return data.GetRawText();
            }

            // The generic backstop stores the whole envelope; a typed large result stores the payload alone.
            return TryGetPropertyIgnoreCase(data, WireKeys.SuccessData, out _)
                ? data.GetRawText()
                : "{\"" + WireKeys.SuccessData + "\":" + data.GetRawText() + "}";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return toolText;
        }
    }

    // The child stores results under its solution root, which is below the worktree root when the solution is in a
    // subfolder. The pointer states it; a stated root outside the worktree is ignored.
    private static string ResultStoreRoot(JsonElement pointer, string allowedRoot)
    {
        var stated = ReadString(pointer, "solutionRoot");
        if (string.IsNullOrEmpty(stated))
        {
            return allowedRoot;
        }

        var allowed = Path.GetFullPath(allowedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(stated).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.StartsWith(allowed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : allowedRoot;
    }

    private static string? ReadString(JsonElement element, string name) =>
    TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
