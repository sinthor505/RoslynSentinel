using System.Linq;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// RunTest counterpart to BuildResultProjector. Truncation is applied at the tool boundary
/// (after ParseTrx), not inside ParseTrx, so the engine keeps full data.
/// </summary>
public static class TestRunResultProjector
{
    /// <summary>Message characters shared inline by the first failed rows (offload threshold 19,200).</summary>
    public const int SharedMessageBudget = 8000;

    /// <summary>Most output characters a failed row carries inline; the end of the output is kept.</summary>
    public const int MaxInlineOutputChars = 2000;

    private const int MaxMessageLength = 300;
    private const int MaxTrailingMessageLength = 150;
    private const int MaxStackChars = 300;
    private const int MaxStackLines = 2;
    private const int MaxDetailedRows = 10;
    private const int MaxFailureGroups = 10;

    /// <summary>Projects a test run result for output: truncates messages and stacks, drops streams and output unless requested.</summary>
    public static TestRunResult Project(TestRunResult result, TestResultsFilter resultsType, bool includeOutput)
    {
        var failedRows = result.Results.Count(row => row.Outcome == TestOutcome.Failed);
        var failedShare = Math.Max(MaxMessageLength, SharedMessageBudget / Math.Max(1, Math.Min(failedRows, MaxDetailedRows)));
        var rows = new List<TestCaseResult>(result.Results.Count);
        var failedSeen = 0;
        for (var index = 0; index < result.Results.Count; index++)
        {
            var row = result.Results[index];
            var detailed = index < MaxDetailedRows;
            var messageLimit = detailed ? MaxMessageLength : MaxTrailingMessageLength;
            if (row.Outcome == TestOutcome.Failed)
            {
                messageLimit = failedSeen++ < MaxDetailedRows ? failedShare : MaxTrailingMessageLength;
            }

            rows.Add(ProjectRow(row, detailed, messageLimit, includeOutput));
        }

        var keepStreams = includeOutput || (result.RunFiles is null && (!result.RanToCompletion || result.TotalCount == 0));
        var matchingCount = resultsType switch
        {
            TestResultsFilter.failed => result.FailedCount,
            TestResultsFilter.skipped => result.SkippedCount,
            _ => result.TotalCount,
        };

        return result with
        {
            Results = rows,
            StdoutTail = keepStreams ? result.StdoutTail : null,
            StderrTail = keepStreams ? result.StderrTail : null,
            FailureSummary = result.FailureSummary.Take(MaxFailureGroups).ToList(),
            OmittedResultCount = Math.Max(0, matchingCount - result.Results.Count),
            PassedOnRerun = result.PassedOnRerun?
                .Select(pass => pass with { FirstRunMessage = Truncate(pass.FirstRunMessage, MaxTrailingMessageLength) })
                .ToList(),
        };
    }

    private static TestCaseResult ProjectRow(TestCaseResult row, bool detailed, int messageLimit, bool includeOutput)
    {
        return row with
        {
            ErrorMessage = Truncate(row.ErrorMessage, messageLimit),
            ErrorStackTrace = detailed ? TrimStack(row.ErrorStackTrace) : null,
            Output = includeOutput && row.Outcome == TestOutcome.Failed ? KeepTail(row.Output) : null,
        };
    }

    private static string? KeepTail(string? output)
    {
        var trimmed = output?.TrimEnd();
        if (trimmed is null || trimmed.Length <= MaxInlineOutputChars)
        {
            return trimmed;
        }

        return "[truncated] " + trimmed[^MaxInlineOutputChars..];
    }

    private static string? TrimStack(string? stack)
    {
        if (stack is null)
        {
            return null;
        }

        var lines = stack
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Take(MaxStackLines);

        return Truncate(string.Join("\n", lines), MaxStackChars);
    }

    private static string? Truncate(string? text, int limit)
    {
        const string ellipsis = "...";
        if (text is null || text.Length <= limit)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, limit - ellipsis.Length), ellipsis);
    }
}
