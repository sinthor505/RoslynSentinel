using Microsoft.CodeAnalysis;

using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.LineEndings;

public static class EditorConfigEolReader
{
    // Keyed by directory plus extension, not by file: [*.cs] style globs make the result depend on the file name.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Signature, string? Value)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns every existing .editorconfig from <paramref name="directory"/> up to the filesystem root, nearest first.</summary>
    private static List<string> FindEditorConfigPaths(string directory, IFileSystem fileSystem)
    {
        var paths = new List<string>();
        for (var dir = directory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var candidate = Path.Combine(dir, ".editorconfig");
            if (fileSystem.FileExists(candidate))
            {
                paths.Add(candidate);
            }
        }

        return paths;
    }

    private static string BuildSignature(List<string> editorConfigPaths, IFileSystem fileSystem)
    {
        return string.Join(";", editorConfigPaths.Select(path => path + "|" + fileSystem.GetLastWriteTimeUtc(path).Ticks));
    }

    /// <summary>Parses the .editorconfig files and returns the effective end_of_line for the source path, or null.</summary>
    private static string? ReadEndOfLine(string fullPath, List<string> editorConfigPaths, IFileSystem fileSystem)
    {
        // AnalyzerConfigSet drops configs above a root = true file, so the full walk is safe to pass in.
        // The read is the unlocked one, waited for: the callers of Read are synchronous.
        var configs = editorConfigPaths
            .Select(path => AnalyzerConfig.Parse(fileSystem.ReadAllTextUnlockedAsync(path, CancellationToken.None).GetAwaiter().GetResult(), path))
            .ToList();
        if (configs.Count == 0)
        {
            return null;
        }

        var options = AnalyzerConfigSet.Create(configs).GetOptionsForSourcePath(fullPath).AnalyzerOptions;
        if (!options.TryGetValue("end_of_line", out var value))
        {
            return null;
        }

        var trimmed = value.Trim().ToLowerInvariant();
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary>
    /// Returns the lowercased, trimmed <c>end_of_line</c> value that .editorconfig files apply to
    /// <paramref name="filePath"/>, or null when none applies or none sets it. Never throws.
    /// The file itself does not need to exist.
    /// </summary>
    public static string? Read(string filePath) => Read(filePath, DiskFileSystem.Instance);

    /// <summary>Same as <see cref="Read(string)"/>, reading the .editorconfig files through <paramref name="fileSystem"/>.</summary>
    public static string? Read(string filePath, IFileSystem fileSystem)
    {
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            var editorConfigPaths = FindEditorConfigPaths(directory, fileSystem);
            // Stat-only signature so that editing .editorconfig is picked up without a server restart.
            var signature = BuildSignature(editorConfigPaths, fileSystem);
            var cacheKey = directory + "|" + Path.GetExtension(fullPath).ToLowerInvariant();
            if (Cache.TryGetValue(cacheKey, out var cached) && cached.Signature == signature)
            {
                return cached.Value;
            }

            var value = ReadEndOfLine(fullPath, editorConfigPaths, fileSystem);
            Cache[cacheKey] = (signature, value);
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
