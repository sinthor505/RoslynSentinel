using System;
using System.Collections.Generic;
using System.IO;

namespace RoslynSentinel.Tests.Server;

// RatchetBaselineFile.cs (bodies: Step 2)
public sealed record BaselineWording(string NewEntryPrefix, string StaleEntryPrefix, string FixAdvice, string StaleAdvice, string RewriteAdvice);

public sealed record BaselineDrift(IReadOnlyList<string> NewEntries, IReadOnlyList<string> StaleEntries)
{
    public bool IsEmpty => NewEntries.Count == 0 && StaleEntries.Count == 0;
}

public static class RatchetBaselineFile
{
    public static IReadOnlyList<string> Entries(IEnumerable<string> fileLines)
    {
        var entries = new List<string>();
        foreach (var raw in fileLines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            entries.Add(line);
        }

        return entries;
    }

    public static IReadOnlyList<string> Load(string path)
    {
        if (!File.Exists(path))
        {
            return new List<string>();
        }

        return Entries(File.ReadAllLines(path));
    }

    public static BaselineDrift Compare(IReadOnlyList<string> current, IReadOnlyList<string> baseline)
    {
        var currentCounts = CountOccurrences(current);
        var baselineCounts = CountOccurrences(baseline);
        var newEntries = new List<string>();
        var staleEntries = new List<string>();

        foreach (var (line, count) in currentCounts)
        {
            var extra = count - baselineCounts.GetValueOrDefault(line);
            for (var i = 0; i < extra; i++)
            {
                newEntries.Add(line);
            }
        }

        foreach (var (line, count) in baselineCounts)
        {
            var extra = count - currentCounts.GetValueOrDefault(line);
            for (var i = 0; i < extra; i++)
            {
                staleEntries.Add(line);
            }
        }

        newEntries.Sort(StringComparer.Ordinal);
        staleEntries.Sort(StringComparer.Ordinal);
        return new BaselineDrift(newEntries, staleEntries);
    }

    private static Dictionary<string, int> CountOccurrences(IEnumerable<string> lines)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            counts[line] = counts.GetValueOrDefault(line) + 1;
        }

        return counts;
    }

    public static string? Describe(BaselineDrift drift, BaselineWording wording)
    {
        if (drift.IsEmpty)
        {
            return null;
        }

        var lines = new List<string>();
        foreach (var entry in drift.NewEntries)
        {
            lines.Add(wording.NewEntryPrefix + entry);
        }

        foreach (var entry in drift.StaleEntries)
        {
            lines.Add(wording.StaleEntryPrefix + entry);
        }

        if (drift.NewEntries.Count > 0 && wording.FixAdvice.Length > 0)
        {
            lines.Add(wording.FixAdvice);
        }

        if (drift.StaleEntries.Count > 0 && wording.StaleAdvice.Length > 0)
        {
            lines.Add(wording.StaleAdvice);
        }

        if (wording.RewriteAdvice.Length > 0)
        {
            lines.Add(wording.RewriteAdvice);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static string RewriteRefused(string path, IReadOnlyList<string> newEntries)
    {
        var lines = new List<string>
        {
            "Refused to rewrite " + path + ": the rewrite would add " + newEntries.Count + " line(s):",
        };
        foreach (var entry in newEntries)
        {
            lines.Add("  " + entry);
        }

        lines.Add("A rewrite only removes lines. A new line is added by editing the file by hand.");
        return string.Join(Environment.NewLine, lines);
    }

    public static string? TryRewrite(string path, IReadOnlyList<string> fileLines)
    {
        if (File.Exists(path))
        {
            var added = Compare(Entries(fileLines), Load(path)).NewEntries;
            if (added.Count > 0)
            {
                return RewriteRefused(path, added);
            }
        }

        File.WriteAllLines(path, fileLines);
        return null;
    }
}
