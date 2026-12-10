using System.Text.Json;
using System.Text.Json.Nodes;

namespace RoslynSentinel.Common.Paging;

/// <summary>
/// Wire-size budgeting for text lines: how many JSON-escaped characters a string takes on the wire, and how many
/// leading lines of a text fit the inline budget. Budget and threshold come from <see cref="LargeResultHelper"/>
/// for <see cref="InlineBudgetClass.Default"/>.
/// </summary>
public static class ContentBudget
{
    /// <summary>
    /// Length of <paramref name="content"/> as its JSON-escaped form appears on the wire, without the two surrounding
    /// quotes. Escapes count at their escaped length (a double quote, or a CR or LF, costs two characters).
    /// </summary>
    /// <param name="content">The text to measure.</param>
    /// <param name="wireOptions">Serializer options the wire uses; null means <see cref="SentinelToolFactory.WireSerializerOptions"/>.</param>
    /// <returns>The escaped length in characters, excluding the quotes.</returns>
    public static int WireLength(string content, JsonSerializerOptions? wireOptions = null)
    {
        return JsonValue.Create(content)!.ToJsonString(wireOptions ?? SentinelToolFactory.WireSerializerOptions).Length - 2;
    }

    /// <summary><see cref="FitLineCount(IReadOnlyList{string}, int, out bool)"/> without the long-line flag.</summary>
    public static int FitLineCount(IReadOnlyList<string> lines, int reservedChars = 1024) =>
        FitLineCount(lines, reservedChars, out _);

    /// <summary>
    /// How many leading lines to return from <paramref name="lines"/> so the text fits the inline budget.
    /// Lines are passed with their line terminators, and each line's cost is its <see cref="WireLength"/>.
    /// </summary>
    /// <remarks>
    /// Returns <c>lines.Count</c> when the whole text plus <paramref name="reservedChars"/> is within the offload
    /// threshold. Otherwise it returns the largest n whose first n lines total at most
    /// <c>min(budget, threshold - reservedChars)</c>. When not even the first line fits that cap, it returns 1: the
    /// line goes alone and <paramref name="firstLineExceedsBudget"/> is true. That includes a cap of zero or less
    /// (a very large <paramref name="reservedChars"/>), so a caller always advances by at least one line.
    /// </remarks>
    /// <param name="lines">The lines in order, each with its terminator.</param>
    /// <param name="reservedChars">Characters the caller reserves for the rest of the envelope.</param>
    /// <param name="firstLineExceedsBudget">True when the first line did not fit and is returned alone.</param>
    /// <returns>The number of leading lines to return; 0 only when <paramref name="lines"/> is empty.</returns>
    public static int FitLineCount(IReadOnlyList<string> lines, int reservedChars, out bool firstLineExceedsBudget)
    {
        firstLineExceedsBudget = false;
        int threshold = LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);
        int budget = LargeResultHelper.BudgetChars(InlineBudgetClass.Default);

        long total = 0;
        foreach (string line in lines)
        {
            total += WireLength(line);
        }

        if (total + reservedChars <= threshold)
        {
            return lines.Count;
        }

        long cap = Math.Min(budget, (long)threshold - reservedChars);
        long used = 0;
        int count = 0;
        while (count < lines.Count)
        {
            used += WireLength(lines[count]);
            if (used > cap)
            {
                break;
            }

            count++;
        }

        if (count > 0 || lines.Count == 0)
        {
            return count;
        }

        firstLineExceedsBudget = lines[0].Length > 0;
        return 1;
    }
}
