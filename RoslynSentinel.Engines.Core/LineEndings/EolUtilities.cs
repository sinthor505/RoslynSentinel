using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Core.LineEndings;

/// <summary>How ReadFile renders line endings: none leaves the output unchanged, summary adds a lineEndings field, all also annotates every source line with its terminator.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LineEndingDisplay
{
    None,
    Summary,
    All,
}

public static class EolUtilities
{
    /// <summary>Detects the dominant line-ending style in a string: CRLF (\r\n), LF (\n), or CR (\r).</summary>
    public static string DetectDominantEol(string content)
    {
        // Shares EolChangeGuard.Count and EolCounts.Dominant's tie-break. Intended change: a text with more lone CRs
        // than lone LFs (and at least one LF) now returns "\r"; the old code returned "\n".
        return EolChangeGuard.Count(content).DominantTerminator;
    }

    public static string DetectDominantEol(SourceText sourceText)
    {
        var endings = sourceText.Lines
            .Select(l => sourceText.GetSubText(TextSpan.FromBounds(l.End, l.EndIncludingLineBreak)).ToString())
            .ToList();
        return endings
            .Where(e => e.Length > 0)
            .GroupBy(e => e)
            .OrderByDescending(g => g.Count())
            // Ties break CRLF, LF, CR, then other terminators, matching EolCounts.Dominant.
            .ThenBy(g => g.Key == "\r\n" ? 0 : g.Key == "\n" ? 1 : g.Key == "\r" ? 2 : 3)
            .Select(g => g.Key)
            .FirstInOrderOrDefault() ?? Environment.NewLine;
    }

    /// <summary>
    /// The line ending to hand to code that renders a node from scratch with a fixed end-of-line (for example the
    /// <c>NormalizeWhitespace</c> call in <c>AttributeTextEditBuilder</c>) for a node that will be inserted into
    /// <paramref name="sourceText"/>: "\r\n" when the text's dominant line ending is CRLF, otherwise "\n". Such
    /// renderers expect only "\n" or "\r\n", while <see cref="DetectDominantEol(SourceText)"/> can also return a lone CR,
    /// U+0085 or U+2028 (a legacy or unusual file); the write path then normalizes the changed lines to the
    /// file's own dominant ending (see <see cref="NormalizeEolOfChangedLines"/>), so the new node only needs one of
    /// those two styles.
    /// An empty text (no line breaks) yields the platform default when that is CRLF, else "\n".
    /// </summary>
    public static string DetectNormalizableEol(SourceText sourceText)
    {
        return DetectDominantEol(sourceText) == "\r\n" ? "\r\n" : "\n";
    }

    public static string NormalizeEol(string content, string dominantEol)
    {
        var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
        return dominantEol == "\n" ? normalized : normalized.Replace("\n", dominantEol);
    }

    /// <summary>
    /// Describes mixed line endings for a read-side finding: null when the text uses at most one line-ending style,
    /// otherwise the per-style counts, the dominant style and the 1-based numbers of up to 20 lines whose terminator
    /// differs from it (followed by "(+N more)" when truncated).
    /// </summary>
    public static string? DescribeMixedLineEndings(string text)
    {
        var counts = EolChangeGuard.Count(text);
        if (counts.Total == 0 || counts.IsSingleStyle)
        {
            return null;
        }

        const int maxListed = 20;
        var dominant = counts.Dominant;
        var listed = new List<int>();
        int mismatched = 0;
        int line = 0;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            string? style = null;
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    style = "CRLF";
                    i++;
                }
                else
                {
                    style = "CR";
                }
            }
            else if (c == '\n')
            {
                style = "LF";
            }

            if (style is null)
            {
                continue;
            }

            line++;
            if (style != dominant)
            {
                mismatched++;
                if (listed.Count < maxListed)
                {
                    listed.Add(line);
                }
            }
        }

        var more = mismatched > listed.Count ? $" (+{mismatched - listed.Count} more)" : string.Empty;
        return $"Line endings are mixed: {counts.Crlf} CRLF, {counts.Lf} LF, {counts.Cr} CR. " +
            $"Lines not ending in the dominant style ({dominant}): {string.Join(", ", listed)}{more}. " +
            "The next write through the server converts the whole file to the configured EOL policy.";
    }

    /// <summary>
    /// Describes the line endings of a whole text for the ReadFile lineEndings field: per-style counts, the dominant
    /// style, whether the text ends with a line break and, for a mixed text, the 1-based numbers of up to 20 lines whose
    /// terminator differs from the dominant style (followed by "(+N more)" when truncated).
    /// </summary>
    public static string DescribeLineEndings(string text)
    {
        var counts = EolChangeGuard.Count(text);
        if (counts.Total == 0)
        {
            return "Line endings: none (no line breaks)";
        }

        var finalNewline = text.EndsWith('\n') || text.EndsWith('\r') ? "yes" : "no";
        var countsText = $"Line endings: CRLF={counts.Crlf}, LF={counts.Lf}, CR={counts.Cr}";
        if (counts.IsSingleStyle)
        {
            return $"{countsText}; uniform {counts.Dominant}; final newline: {finalNewline}";
        }

        const int maxListed = 20;
        var dominant = counts.Dominant;
        var listed = new List<int>();
        int mismatched = 0;
        int line = 0;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            string? style = null;
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    style = "CRLF";
                    i++;
                }
                else
                {
                    style = "CR";
                }
            }
            else if (c == '\n')
            {
                style = "LF";
            }

            if (style is null)
            {
                continue;
            }

            line++;
            if (style != dominant)
            {
                mismatched++;
                if (listed.Count < maxListed)
                {
                    listed.Add(line);
                }
            }
        }

        var more = mismatched > listed.Count ? $" (+{mismatched - listed.Count} more)" : string.Empty;
        return $"{countsText}; dominant {dominant}; final newline: {finalNewline}; " +
            $"lines not ending in {dominant}: {string.Join(", ", listed)}{more}";
    }

    /// <summary>
    /// Renders each line of a text as its own text followed by a marker for the terminator it really has (CRLF, LF or
    /// CR, or EOF for a final line with no terminator), then a line break. The result is for reading only and is not
    /// verbatim source.
    /// </summary>
    public static string AnnotateLineEndings(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length + 16);
        foreach (var (lineText, eol) in SplitLinesWithEol(text))
        {
            var marker = eol switch
            {
                "\r\n" => "<CRLF>",
                "\n" => "<LF>",
                "\r" => "<CR>",
                _ => "<EOF>",
            };
            builder.Append(lineText).Append(marker);
            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>
    /// Normalizes line endings the way a write to an EXISTING file should: only the lines the change added or
    /// rewrote take <paramref name="dominantEol"/>; every line that survives from <paramref name="before"/> keeps its
    /// own original terminator, and a removed line takes its terminator with it. This differs from
    /// <see cref="NormalizeEol"/>, which rewrites the whole content and so silently turns the stray lines of a
    /// mixed-EOL file (e.g. two CRLF lines in an otherwise-LF file) into the dominant style - a change
    /// <see cref="EolChangeGuard"/> classifies as "no EOL change" on the way in but refuses on the way back out.
    /// Lines are matched by text (terminator excluded) with a common prefix/suffix trim and an LCS over the
    /// differing middle; a middle too large for the LCS table is treated as entirely changed. A matched line keeps the
    /// pre-image terminator unless one side has none (final line without a newline), in which case the proposed side
    /// decides (absent stays absent, present becomes <paramref name="dominantEol"/>). For a single-style pre-image
    /// that passed <see cref="EolChangeGuard"/> the result equals <see cref="NormalizeEol"/>. A null
    /// <paramref name="before"/> (new file) falls back to <see cref="NormalizeEol"/>.
    /// </summary>
    public static string NormalizeEolOfChangedLines(string? before, string after, string dominantEol)
    {
        if (before is null)
        {
            return NormalizeEol(after, dominantEol);
        }

        var oldLines = SplitLinesWithEol(before);
        var newLines = SplitLinesWithEol(after);

        // match[j] = index of the pre-image line that new line j is, or -1 when the line is added/rewritten.
        var match = new int[newLines.Count];
        Array.Fill(match, -1);

        int prefix = 0;
        int maxPrefix = Math.Min(oldLines.Count, newLines.Count);
        while (prefix < maxPrefix && oldLines[prefix].Text == newLines[prefix].Text)
        {
            match[prefix] = prefix;
            prefix++;
        }

        int suffix = 0;
        int maxSuffix = maxPrefix - prefix;
        while (suffix < maxSuffix &&
               oldLines[oldLines.Count - 1 - suffix].Text == newLines[newLines.Count - 1 - suffix].Text)
        {
            match[newLines.Count - 1 - suffix] = oldLines.Count - 1 - suffix;
            suffix++;
        }

        MatchMiddle(oldLines, prefix, oldLines.Count - suffix, newLines, prefix, newLines.Count - suffix, match);

        var result = new System.Text.StringBuilder(after.Length);
        for (int j = 0; j < newLines.Count; j++)
        {
            var (text, eol) = newLines[j];
            result.Append(text);
            if (eol.Length == 0)
            {
                continue;
            }

            var originalEol = match[j] >= 0 ? oldLines[match[j]].Eol : string.Empty;
            result.Append(originalEol.Length > 0 ? originalEol : dominantEol);
        }

        return result.ToString();
    }

    // Splits into (text, terminator) pairs, recognizing CRLF, LF and lone CR. A final line without a
    // terminator gets an empty Eol.
    private static List<(string Text, string Eol)> SplitLinesWithEol(string content)
    {
        var lines = new List<(string Text, string Eol)>();
        int start = 0;
        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (c == '\n')
            {
                lines.Add((content[start..i], "\n"));
                start = i + 1;
            }
            else if (c == '\r')
            {
                if (i + 1 < content.Length && content[i + 1] == '\n')
                {
                    lines.Add((content[start..i], "\r\n"));
                    i++;
                }
                else
                {
                    lines.Add((content[start..i], "\r"));
                }

                start = i + 1;
            }
        }

        if (start < content.Length)
        {
            lines.Add((content[start..], string.Empty));
        }

        return lines;
    }

    // Fills match[] for the differing middle (old [oldStart, oldEnd) vs new [newStart, newEnd)) with a
    // longest-common-subsequence over line text. match[newIndex] = oldIndex for matched lines, untouched otherwise.
    // A middle whose LCS table would exceed ~4M cells is treated as entirely changed (its lines take the dominant
    // EOL), which over-normalizes rather than failing or allocating without bound.
    private static void MatchMiddle(
        List<(string Text, string Eol)> oldLines, int oldStart, int oldEnd,
        List<(string Text, string Eol)> newLines, int newStart, int newEnd,
        int[] match)
    {
        const long maxCells = 4_000_000;
        int n = oldEnd - oldStart;
        int m = newEnd - newStart;
        if (n == 0 || m == 0 || (long)(n + 1) * (m + 1) > maxCells)
        {
            return;
        }

        // lcs[i, j] = LCS length of old[oldStart + i ..] and new[newStart + j ..].
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = oldLines[oldStart + i].Text == newLines[newStart + j].Text
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        int a = 0;
        int b = 0;
        while (a < n && b < m)
        {
            if (oldLines[oldStart + a].Text == newLines[newStart + b].Text)
            {
                match[newStart + b] = oldStart + a;
                a++;
                b++;
            }
            else if (lcs[a + 1, b] >= lcs[a, b + 1])
            {
                a++;
            }
            else
            {
                b++;
            }
        }
    }
}
