namespace RoslynSentinel.Tests.Server;

// Reads a repo-relative baseline list: one entry per line; blank lines and lines starting with '#' are skipped.
internal static class BaselineFile
{
    internal static IReadOnlySet<string> ReadSet(string repoRelativePath)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var path = Path.Combine(GeneratedDocFile.GetRepoRoot(), repoRelativePath);
        if (!File.Exists(path))
        {
            return set;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            set.Add(line);
        }

        return set;
    }
}
