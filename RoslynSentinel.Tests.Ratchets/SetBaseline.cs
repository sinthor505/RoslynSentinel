using NUnit.Framework;

namespace RoslynSentinel.Tests.Ratchets;

// DTO-EXEMPT: static test helper, no data type.
// Shared read, compare and write for the set-baseline ratchets (SdkReferenceRatchetTests, ProjectDirectionRatchetTests,
// AgentLoopReferenceRatchetTests). A baseline is a set of keys, one per line, each with a reason: "<key> | <reason>".
// The measured set must equal the baseline: a new key fails (fix it, or add a line with a reason), and a stale key fails too
// (remove its line) so the list only shrinks. Refresh by setting SourceCountBaseline.UpdateEnvVar to 1 and running the test:
// the run rewrites the file, keeps the reason of every key already present, gives a new key the placeholder reason, and fails.
internal static class SetBaseline
{
    public const string ReasonPlaceholder = "TODO: add reason";
    private const string Separator = " | ";

    public static void Verify(
        string repoRoot,
        string baselineRelativePath,
        IReadOnlyCollection<string> measured,
        IReadOnlyList<string> headerLines,
        string failureAdvice)
    {
        var path = Path.Combine(repoRoot, baselineRelativePath);
        var existing = File.Exists(path) ? Load(path) : new Dictionary<string, string>(StringComparer.Ordinal);

        if (Environment.GetEnvironmentVariable(SourceCountBaseline.UpdateEnvVar) == "1")
        {
            var lines = new List<string>(headerLines);
            lines.AddRange(measured.Order(StringComparer.Ordinal)
                .Select(key => key + Separator + (existing.TryGetValue(key, out var reason) ? reason : ReasonPlaceholder)));
            File.WriteAllLines(path, lines);
            Assert.Fail("baseline written: " + path + "; entries: " + measured.Count + ". Add a reason to every line, then rerun without " + SourceCountBaseline.UpdateEnvVar + ".");
        }

        var extra = measured.Except(existing.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(key => "new (not in the baseline): " + key);
        var stale = existing.Keys.Except(measured, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(key => "stale (in the baseline, no longer found; remove its line): " + key);
        var placeholders = existing.Where(pair => pair.Value.StartsWith(ReasonPlaceholder, StringComparison.Ordinal))
            .Select(pair => "no reason: " + pair.Key);
        var differences = extra.Concat(stale).Concat(placeholders).ToList();

        Assert.That(
            differences,
            Is.Empty,
            "Measured set differs from " + baselineRelativePath + ":\n  " + string.Join("\n  ", differences) + "\n" + failureAdvice
                + "\nRefresh only after a deliberate change: set " + SourceCountBaseline.UpdateEnvVar + "=1 and rerun this test.");
    }

    // Non-comment lines "<key> | <reason>". A line without a reason throws: every baseline line carries one.
    private static Dictionary<string, string> Load(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var split = line.IndexOf(Separator, StringComparison.Ordinal);
            if (split < 0 || line[(split + Separator.Length)..].Trim().Length == 0)
            {
                throw new InvalidDataException("Baseline line has no reason (expected '<key> | <reason>'): " + line);
            }

            result[line[..split]] = line[(split + Separator.Length)..].Trim();
        }

        return result;
    }
}
