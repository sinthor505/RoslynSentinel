namespace RoslynSentinel.Common;

internal static class WatcherPathFilters
{
    // Filename patterns the solution and out-of-tree watchers subscribe to (FileSystemWatcher.Filters).
    // .props/.targets cover Directory.Build.props, Directory.Build.targets and Directory.Packages.props; a change to one takes the full reload like a .csproj.
    internal static readonly string[] WatchedFilePatterns = { "*.cs", "*.csproj", "*.sln", "*.slnx", "*.props", "*.targets" };

    // True when the file extension (with the dot) is one OnFileSystemChanged acts on; must stay in step with WatchedFilePatterns.
    // TODO: derive IsWatchedExtension from WatchedFilePatterns (single definition)
    internal static bool IsWatchedExtension(string extension)
        => extension.ToLowerInvariant() is ".cs" or ".csproj" or ".sln" or ".slnx" or ".props" or ".targets";

    // Directory-segment names whose contents are never watched (build output, VCS, IDE, packages, harness clones).
    private static readonly string[] IgnoredWatcherDirectoryNames = { "bin", "obj", ".git", ".vs", "node_modules", "Worktree" };

    // True when any DIRECTORY segment of the path equals an ignored name. The final file-name segment is
    // excluded, so a file called "obj.cs" is not ignored.
    internal static bool IsIgnoredWatcherPath(string fullPath)
    {
        var segments = fullPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length - 1; i++)
        {
            foreach (var ignored in IgnoredWatcherDirectoryNames)
            {
                if (string.Equals(segments[i], ignored, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool IsUnderDirectory(string candidate, string root)
    {
        var rootWithSep = root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }
}
