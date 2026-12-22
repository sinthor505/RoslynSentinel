namespace RoslynSentinel.Engines.Core.Workspace;

// What a DebouncedFileWatcher root reported. RenamedFrom is the OLD path of a rename (emitted before the Renamed event).
internal enum WatchedFileEventKind
{
    Changed,
    Created,
    Deleted,
    Renamed,
    RenamedFrom,
}

internal readonly record struct WatchedFileEvent(string FullPath, WatchedFileEventKind Kind);

// Latched watcher health: Overflowed = the OS buffer overflowed (events lost); Errored = any watcher error.
internal readonly record struct WatcherFaults(bool Overflowed, bool Errored);
