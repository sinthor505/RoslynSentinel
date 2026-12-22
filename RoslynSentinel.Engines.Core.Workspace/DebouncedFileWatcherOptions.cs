namespace RoslynSentinel.Engines.Core.Workspace;

// Pure data for a DebouncedFileWatcher. Patterns are "*.<ext>" and are also the FileSystemWatcher.Filters;
// IgnoredDirectoryNames must compare case-insensitively (WatcherPathFilters builds it with OrdinalIgnoreCase).
internal sealed record DebouncedFileWatcherOptions(
    IReadOnlyList<string> Patterns,
    IReadOnlySet<string> IgnoredDirectoryNames,
    TimeSpan Debounce,
    NotifyFilters NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
    int BufferSize = 64 * 1024,
    bool IncludeSubdirectories = true);
