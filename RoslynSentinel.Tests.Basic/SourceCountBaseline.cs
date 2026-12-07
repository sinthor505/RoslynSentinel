using NUnit.Framework;

namespace RoslynSentinel.Tests.Engines.Basic;

// Shared read, compare and write for the source-count ratchets. Each ratchet counts something per source file, keyed by file
// name (equal names are summed), and keeps the counts in a baseline file under docs/. Growth fails; a decrease passes with a
// warning that the baseline can be lowered. Refresh by setting UpdateEnvVar to 1 and running the ratchet test.
internal static class SourceCountBaseline
{
    public const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES";

    // Adds n to the count of fileName. Zero counts are ignored, so files without matches never enter the map.
    public static void Tally(SortedDictionary<string, int> counts, string fileName, int n)
    {
        if (n <= 0)
        {
            return;
        }

        counts.TryGetValue(fileName, out var existing);
        counts[fileName] = existing + n;
    }

    // With UpdateEnvVar set to 1, writes the measured counts as the baseline and returns. Otherwise fails when any file's
    // count exceeds its baseline (a missing file counts as 0) and warns about files whose count fell below the baseline.
    public static void Verify(
        string repoRoot,
        string baselineRelativePath,
        SortedDictionary<string, int> measured,
        IReadOnlyList<string> headerLines,
        string failureAdvice,
        string updateEnvVar = UpdateEnvVar)
    {
        var baselinePath = Path.Combine(repoRoot, baselineRelativePath);
        if (Environment.GetEnvironmentVariable(updateEnvVar) == "1")
        {
            Write(baselinePath, measured, headerLines);
            TestContext.Out.WriteLine($"baseline written: {baselinePath}; files: {measured.Count}");
            return;
        }

        var baseline = Load(baselinePath);

        var problems = new List<string>();
        foreach (var (name, count) in measured)
        {
            var allowed = CountOf(baseline, name);
            if (count > allowed)
            {
                problems.Add($"{name}: {count} (baseline {allowed})");
            }
        }

        var fell = new List<string>();
        foreach (var (name, allowed) in baseline)
        {
            var count = CountOf(measured, name);
            if (count < allowed)
            {
                fell.Add($"{name}: {count} (baseline {allowed})");
            }
        }

        if (fell.Count > 0)
        {
            Assert.Warn("Counts below baseline; lower the baseline with " + updateEnvVar + "=1:\n  " + string.Join("\n  ", fell));
        }

        Assert.That(
            problems,
            Is.Empty,
            "Counts above baseline:\n  " + string.Join("\n  ", problems) + "\n" + failureAdvice
                + "\nRefresh only after a deliberate change: set " + updateEnvVar + "=1 and rerun this test.");
    }

    private static int CountOf(IDictionary<string, int> map, string name) =>
        map.TryGetValue(name, out var count) ? count : 0;

    private static Dictionary<string, int> Load(string path)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return result;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var split = line.LastIndexOf(" | ", StringComparison.Ordinal);
            if (split < 0 || !int.TryParse(line[(split + 3)..], out var count))
            {
                throw new InvalidDataException("Malformed source-count baseline line: " + line);
            }

            result[line[..split]] = count;
        }

        return result;
    }

    private static void Write(string path, SortedDictionary<string, int> measured, IReadOnlyList<string> headerLines)
    {
        var entries = measured.Where(pair => pair.Value > 0).ToList();
        var lines = new List<string>(headerLines)
        {
            "# Total: " + entries.Sum(pair => pair.Value),
        };
        lines.AddRange(entries.Select(pair => $"{pair.Key} | {pair.Value}"));
        File.WriteAllLines(path, lines);
    }
}
