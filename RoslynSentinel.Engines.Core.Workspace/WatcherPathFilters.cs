namespace RoslynSentinel.Engines.Core.Workspace;

internal static class WatcherPathFilters
{
    // Filename patterns the solution and out-of-tree watchers subscribe to (FileSystemWatcher.Filters).
    // .props/.targets cover Directory.Build.props, Directory.Build.targets and Directory.Packages.props; a change to one takes the full reload like a .csproj.
    internal static readonly string[] WatchedFilePatterns = { "*.cs", "*.csproj", "*.sln", "*.slnx", "*.props", "*.targets" };

    // True when the file extension (with the dot) is one OnFileSystemChanged acts on.
    internal static bool IsWatchedExtension(string extension)
        => DefaultWatchedExtensions.Contains(extension);

    private static readonly HashSet<string> DefaultWatchedExtensions = ExtensionsFromPatterns(WatchedFilePatterns);

    // The single definition of the pattern-to-extension derivation: every pattern is "*.<ext>"; the result holds
    // the extensions with the dot, compared case-insensitively. Any other pattern shape is rejected.
    internal static HashSet<string> ExtensionsFromPatterns(IReadOnlyList<string> patterns)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pattern in patterns)
        {
            if (pattern is null || pattern.Length < 3 || !pattern.StartsWith("*.", StringComparison.Ordinal)
                || pattern.IndexOfAny(new[] { '*', '?', '\\', '/' }, 1) >= 0)
            {
                throw new ArgumentException($"Watcher pattern '{pattern}' must have the shape '*.<ext>'.", nameof(patterns));
            }

            extensions.Add(pattern[1..]);
        }

        return extensions;
    }

    // The options PersistentWorkspaceManager's watcher runs with: today's patterns and ignored names, 500 ms debounce.
    internal static DebouncedFileWatcherOptions CreateDefaultOptions()
        => new(
            WatchedFilePatterns,
            new HashSet<string>(IgnoredWatcherDirectoryNames, StringComparer.OrdinalIgnoreCase),
            TimeSpan.FromMilliseconds(500));

    // Directory-segment names whose contents are never watched (build output, VCS, IDE, packages, harness clones).
    private static readonly string[] IgnoredWatcherDirectoryNames = { "bin", "obj", ".git", ".vs", "node_modules", "Worktree" };

    // True when any DIRECTORY segment of the path equals an ignored name. The final file-name segment is
    // excluded, so a file called "obj.cs" is not ignored.
    internal static bool IsIgnoredWatcherPath(string fullPath)
        => IsIgnoredPath(fullPath, DefaultIgnoredNames);

    private static readonly HashSet<string> DefaultIgnoredNames = new(IgnoredWatcherDirectoryNames, StringComparer.OrdinalIgnoreCase);

    // Same rule with the ignored names supplied (the names set must compare case-insensitively).
    internal static bool IsIgnoredPath(string path, IReadOnlySet<string> ignoredNames)
    {
        var segments = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (ignoredNames.Contains(segments[i]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsUnderDirectory(string candidate, string root)
    {
        var rootWithSep = root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    // The directories that need their own watcher: the given project directories that lie outside the solution
    // directory's subtree, deduped to the shortest common ancestor so a directory nested inside another candidate
    // (whose recursive watcher already covers it) gets none. Input order is kept.
    internal static IReadOnlyList<string> ComputeOutOfTreeRoots(string solutionDirectory, IEnumerable<string> projectDirectories)
    {
        var solutionDirFull = Path.GetFullPath(solutionDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var outOfTreeDirs = projectDirectories
            .Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Where(d => !IsUnderDirectory(d, solutionDirFull))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Drop any directory that is itself a subdirectory of another candidate -> the parent's
        // recursive watcher already covers it.
        return outOfTreeDirs
            .Where(d => !outOfTreeDirs.Any(other =>
                !string.Equals(other, d, StringComparison.OrdinalIgnoreCase) && IsUnderDirectory(d, other)))
            .ToList();
    }
}
