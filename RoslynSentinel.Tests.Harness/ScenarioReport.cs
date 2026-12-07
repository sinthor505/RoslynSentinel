using RoslynSentinel.Common.AgentLoop;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>Parses the Report block of a final message: lines after the DONE:/BLOCKED: line, form "label: value". A label of more than MaxLabelWords (5) whitespace-separated words is prose that happens to contain a colon, so that line is not a Report line.</summary>
public static class ScenarioReport
{
    private const int MaxLabelWords = 5;
    private static readonly char[] LeadingNoise = { '-', '*', '>', '`', '|', ' ', '\t' };
    private static readonly char[] LabelNoise = { '*', '_', '`', '|', ' ', '\t' };
    private static readonly char[] ValueNoise = { '`', '|', ' ', '\t' };

    /// <summary>
    /// Label to value (labels case-insensitive, first occurrence wins; split on the first ':' only, so a value keeps later colons).
    /// Reads the lines after the DONE:/BLOCKED: line; a message with no such token line is read from its first line (a missing token
    /// is graded by the token check, not here). Empty when there is no report.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Parse(string? finalMessage)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, value) in ReportPairs(finalMessage))
        {
            fields.TryAdd(label, value);
        }

        return fields;
    }

    /// <summary>
    /// The structured part of a final message as text lines: the DONE:/BLOCKED: token line (the first non-blank line when it starts with
    /// a token, otherwise the last such line) followed by one "label: value" line per Report line <see cref="Parse"/> reads (duplicates
    /// kept, in order). Prose outside those lines is not included. Empty when there is neither a token line nor a Report line.
    /// </summary>
    public static IReadOnlyList<string> StructuredLines(string? finalMessage)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(finalMessage))
        {
            return result;
        }

        var tokenLine = Array.Find(finalMessage.Split('\n'), line => !string.IsNullOrWhiteSpace(line));
        if (tokenLine is null || FinalOutcomeToken.Parse(tokenLine) == FinalOutcome.None)
        {
            tokenLine = Array.FindLast(finalMessage.Split('\n'), line => !string.IsNullOrWhiteSpace(line) && FinalOutcomeToken.Parse(line) != FinalOutcome.None);
        }

        if (tokenLine is not null)
        {
            result.Add(tokenLine.Trim());
        }

        foreach (var (label, value) in ReportPairs(finalMessage))
        {
            result.Add(label + ": " + value);
        }

        return result;
    }

    private static IEnumerable<(string Label, string Value)> ReportPairs(string? finalMessage)
    {
        if (string.IsNullOrWhiteSpace(finalMessage))
        {
            yield break;
        }

        var lines = finalMessage.Split('\n');
        var start = 0;
        if (FinalOutcomeToken.Parse(finalMessage) != FinalOutcome.None)
        {
            start = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line)) + 1;
        }

        for (var index = start; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r').TrimStart(LeadingNoise);
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var label = line[..colon].Trim(LabelNoise);
            if (label.Length == 0 || label.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length > MaxLabelWords)
            {
                continue;
            }

            yield return (label, line[(colon + 1)..].Trim(ValueNoise));
        }
    }
}
