using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// How many lines one file's write added and removed, computed from the text diff of its
/// pre-image against the written content. Reported so a caller (or reviewer) can see at a glance
/// whether an edit that should touch a handful of lines actually rewrote the whole file.
/// </summary>
/// <param name="FilePath">Absolute path of the file.</param>
/// <param name="LinesAdded">Lines present after but not before.</param>
/// <param name="LinesRemoved">Lines present before but not after.</param>
/// <param name="Created">True when the file did not exist before the write (new file); omitted from the wire when false.</param>
/// <param name="ChangedRanges">1-based inclusive line ranges in the NEW text that the edit added ("12" for one line, "12-26" for several; adjacent added lines merge), numbered as ReadFile shows them. At most 10 ranges, then a final "+N more" element counting the dropped ones. Null (omitted) for a new file, a deleted file or an edit that only removed lines.</param>
public record FileLineChange(
    string FilePath,
    int LinesAdded,
    int LinesRemoved,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Created = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ChangedRanges = null)
{
    // Ceiling on the edit distance for which the added-line ranges are computed exactly (the Myers backtrack keeps one
    // snapshot per round, O(D^2) ints: about 2M at this bound).
    private const int MaxExactRangeDistance = 2_000;

    // Ranges listed before the rest are folded into one "+N more" element.
    private const int MaxRanges = 10;

    // Ceiling on the line edit distance (removed + added) that is still counted exactly. The exact count costs
    // O((N + M) * D) time and O(D) memory, so this bounds the work (~D^2/2 diagonal steps plus the matching runs).
    private const int MaxEditDistance = 8_000;

    /// <summary>
    /// Counts added/removed lines between <paramref name="before"/> and <paramref name="after"/>
    /// (null before = new file, so every line is added). Lines are compared INCLUDING their line
    /// terminator, so a CRLF to LF rewrite or a lost final newline shows up as changed lines instead
    /// of being invisible. The count is the minimal line edit (the diff behind a longest common
    /// subsequence), computed with Myers' O(ND) algorithm over the differing middle (common
    /// prefix/suffix lines are trimmed first), so it is exact for sparse edits at any file size: a
    /// few changed lines in a 10,000 line file report a few lines. Only when the edit distance
    /// (removed + added) exceeds <see cref="MaxEditDistance"/> is the whole middle counted as removed
    /// and re-added, which over-reports rather than hides a large rewrite.
    /// </summary>
    public static FileLineChange Compute(string filePath, string? before, string? after)
    {
        var oldLines = SplitLines(before ?? string.Empty);
        var newLines = SplitLines(after ?? string.Empty);

        int prefix = 0;
        int maxPrefix = Math.Min(oldLines.Length, newLines.Length);
        while (prefix < maxPrefix && oldLines[prefix] == newLines[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        int maxSuffix = maxPrefix - prefix;
        while (suffix < maxSuffix &&
               oldLines[oldLines.Length - 1 - suffix] == newLines[newLines.Length - 1 - suffix])
        {
            suffix++;
        }

        var oldMiddle = oldLines[prefix..(oldLines.Length - suffix)];
        var newMiddle = newLines[prefix..(newLines.Length - suffix)];

        int editDistance = EditDistance(oldMiddle, newMiddle, MaxEditDistance, out var addedIndexes);

        // A new file has no "changed" region worth a re-read; otherwise the ranges are the added lines of the new text
        // (offset by the trimmed prefix). When no exact indexes exist (distance over MaxExactRangeDistance, over MaxEditDistance,
        // or one side empty) FormatRanges reports the whole trimmed middle: that over-reports, never hides a change.
        bool created = before is null;
        var ranges = created ? null : FormatRanges(addedIndexes, prefix, newMiddle.Length);
        if (editDistance < 0)
        {
            // Too different to count exactly within the work bound: over-report the whole middle.
            return new FileLineChange(filePath, newMiddle.Length, oldMiddle.Length, created, ranges);
        }

        // removed + added = D and 2 * common = N + M - D, so the matched line count follows from D alone.
        int common = (oldMiddle.Length + newMiddle.Length - editDistance) / 2;
        return new FileLineChange(filePath, newMiddle.Length - common, oldMiddle.Length - common, created, ranges);
    }

    /// <summary>
    /// Turns sorted 0-based added-line indexes of the trimmed middle into 1-based range strings of the new text, merging adjacent
    /// lines and capping the list. Null indexes mean "not known exactly": the whole middle is reported as one range. Null when no line was added.
    /// </summary>
    private static List<string>? FormatRanges(int[]? addedIndexes, int prefix, int newMiddleLength)
    {
        if (newMiddleLength == 0)
        {
            return null;
        }

        var all = new List<string>();
        if (addedIndexes == null)
        {
            all.Add(Range(prefix + 1, prefix + newMiddleLength));
        }
        else
        {
            int i = 0;
            while (i < addedIndexes.Length)
            {
                int start = addedIndexes[i];
                int end = start;
                while (i + 1 < addedIndexes.Length && addedIndexes[i + 1] == end + 1)
                {
                    end = addedIndexes[++i];
                }

                all.Add(Range(prefix + start + 1, prefix + end + 1));
                i++;
            }
        }

        if (all.Count == 0)
        {
            return null;
        }

        if (all.Count <= MaxRanges)
        {
            return all;
        }

        var capped = all.GetRange(0, MaxRanges);
        capped.Add($"+{all.Count - MaxRanges} more");
        return capped;
    }

    private static string Range(int first, int last) => first == last ? first.ToString() : $"{first}-{last}";

    /// <summary>Splits into lines that keep their terminating '\n' (and any preceding '\r').</summary>
    private static string[] SplitLines(string text)
    {
        var lines = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines.Add(text.Substring(start, i - start + 1));
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text.Substring(start));
        }

        return lines.ToArray();
    }

    /// <summary>
    /// Minimal edit distance (lines removed + lines added) between two line sequences, by the forward pass of
    /// Myers' O(ND) diff: each round d extends, on every diagonal k = x - y, the furthest point reachable with d
    /// edits, sliding along runs of equal lines for free. Memory is O(D) unless the distance stays within
    /// <see cref="MaxExactRangeDistance"/>, when per-round snapshots (O(D^2)) also yield <paramref name="addedIndexes"/>
    /// (ascending 0-based new-side lines that were added); otherwise it is null. Returns -1 when the distance exceeds <paramref name="maxDistance"/>.
    /// </summary>
    private static int EditDistance(string[] oldLines, string[] newLines, int maxDistance, out int[]? addedIndexes)
    {
        addedIndexes = null;
        int n = oldLines.Length;
        int m = newLines.Length;
        if (n == 0 || m == 0)
        {
            return n + m <= maxDistance ? n + m : -1;
        }

        // Intern each distinct line to an int once, so the inner loop compares ints rather than strings.
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var a = Intern(oldLines, ids);
        var b = Intern(newLines, ids);

        int max = Math.Min(n + m, maxDistance);
        int offset = max + 1;
        var furthestX = new int[(2 * max) + 3];

        // While the distance is still within MaxExactRangeDistance, keep a copy of each finished round (only the k of that
        // round's parity, k = -d, -d + 2, ... d) so the path can be walked back to find the added lines; null once exceeded.
        List<int[]>? trace = new();
        for (int d = 0; d <= max; d++)
        {
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && furthestX[offset + k - 1] < furthestX[offset + k + 1])
                    ? furthestX[offset + k + 1]
                    : furthestX[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                furthestX[offset + k] = x;
                if (x >= n && y >= m)
                {
                    if (trace != null)
                    {
                        addedIndexes = BacktrackAdded(trace, n, m, d);
                    }

                    return d;
                }
            }

            if (trace != null)
            {
                if (d >= MaxExactRangeDistance)
                {
                    trace = null;
                }
                else
                {
                    var snapshot = new int[d + 1];
                    for (int i = 0; i <= d; i++)
                    {
                        snapshot[i] = furthestX[offset - d + (2 * i)];
                    }

                    trace.Add(snapshot);
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// Walks the Myers path back from (n, m) through the per-round snapshots and returns the ascending 0-based indexes of the
    /// new-side lines that were inserted (a move down a diagonal boundary, as opposed to a deletion).
    /// </summary>
    private static int[] BacktrackAdded(List<int[]> trace, int n, int m, int distance)
    {
        var added = new List<int>();
        int x = n;
        int y = m;
        for (int d = distance; d > 0; d--)
        {
            int k = x - y;
            var previous = trace[d - 1];

            // previous holds round d-1: index of diagonal kk is (kk + (d - 1)) / 2. Same choice the forward pass made.
            bool insertion = k == -d || (k != d && previous[(k - 1 + d - 1) / 2] < previous[(k + 1 + d - 1) / 2]);
            int previousK = insertion ? k + 1 : k - 1;
            int previousX = previous[(previousK + d - 1) / 2];
            int previousY = previousX - previousK;
            if (insertion)
            {
                added.Add(previousY);
            }

            x = previousX;
            y = previousY;
        }

        added.Reverse();
        return added.ToArray();
    }

    private static int[] Intern(string[] lines, Dictionary<string, int> ids)
    {
        var result = new int[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            if (!ids.TryGetValue(lines[i], out int id))
            {
                id = ids.Count;
                ids[lines[i]] = id;
            }

            result[i] = id;
        }

        return result;
    }
}
