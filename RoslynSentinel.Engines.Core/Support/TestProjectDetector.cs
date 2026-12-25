using System.Collections.Concurrent;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Detects whether a project is a test project. Results are cached per project file, keyed by
/// path and the file's last-write time, so an edited .csproj is re-read on the next check.</summary>
public static class TestProjectDetector
{

    private static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, bool UsesNUnit)> NUnitCache =
    new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the project file at <paramref name="projectPath"/> references the NUnit test adapter (NUnit3TestAdapter),
    /// the adapter that understands the `TestCategory` filter property the fast RunTest suite uses. Another adapter (xunit)
    /// rejects an unknown filter property, so the fast suite leaves such projects' filter alone. Cached like <see cref="RoslynSentinel.Engines.Core.Lookup.TestProjectCheck.IsTestProject"/>.</summary>
    public static bool UsesNUnitAdapter(string projectPath)
    {
        if (string.IsNullOrEmpty(projectPath) || !File.Exists(projectPath))
            return false;

        var lastWriteUtc = File.GetLastWriteTimeUtc(projectPath);
        if (NUnitCache.TryGetValue(projectPath, out var cached) && cached.LastWriteUtc == lastWriteUtc)
            return cached.UsesNUnit;

        try
        {
            var usesNUnit = File.ReadAllText(projectPath).Contains("NUnit3TestAdapter", StringComparison.OrdinalIgnoreCase);
            NUnitCache[projectPath] = (lastWriteUtc, usesNUnit);
            return usesNUnit;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
