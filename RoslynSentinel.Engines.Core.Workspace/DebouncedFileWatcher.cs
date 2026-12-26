using Microsoft.Extensions.Logging;

namespace RoslynSentinel.Engines.Core.Workspace;

// Thin reusable helper: owns a set of FileSystemWatchers (one per root), the pure path filters, rename old-path
// emission, a latched fault state and the trailing-edge debounce timer. The consumer supplies an accept predicate
// (runs on the watcher thread; true arms the debounce) and a payload-free debounce-elapsed callback (pool thread).
// It takes no workspace lock: the private root-map lock guards only the map, is never held across a consumer
// callback or a FileSystemWatcher.Dispose, and is never taken together with a workspace lock.
internal sealed class DebouncedFileWatcher : IDisposable
{
    private const int OverflowedBit = 1;
    private const int ErroredBit = 2;

    private readonly DebouncedFileWatcherOptions _options;
    private readonly Func<WatchedFileEvent, bool> _accept;
    private readonly Func<Task> _onDebounceElapsed;
    private readonly ILogger _logger;
    private readonly HashSet<string> _extensions;
    private readonly ITimer _timer;
    private readonly object _rootLock = new();
    private readonly Dictionary<string, FileSystemWatcher> _roots = new(StringComparer.OrdinalIgnoreCase);
    private int _faults;
    private int _restarts;
    private int _disposed;

    internal DebouncedFileWatcher(
        DebouncedFileWatcherOptions options,
        Func<WatchedFileEvent, bool> accept,
        Func<Task> onDebounceElapsed,
        ILogger logger,
        TimeProvider? time = null)
    {
        _options = options;
        _accept = accept;
        _onDebounceElapsed = onDebounceElapsed;
        _logger = logger;
        _extensions = WatcherPathFilters.ExtensionsFromPatterns(options.Patterns);
        _timer = (time ?? TimeProvider.System).CreateTimer(OnTimerFired, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    // Snapshot of the watched roots, taken under the root-map lock.
    internal IReadOnlyList<string> WatchedRoots
    {
        get
        {
            lock (_rootLock)
            {
                return _roots.Keys.ToList();
            }
        }
    }

    internal bool HasPendingOverflow => (Volatile.Read(ref _faults) & OverflowedBit) != 0;

    // Non-overflow errors that re-created a root's watcher.
    internal int WatcherRestarts => Volatile.Read(ref _restarts);

    // Creates one watcher for the root; throws on failure, the caller decides. An existing watcher for the same root is replaced.
    internal void AddRoot(string root)
    {
        if (IsDisposed)
        {
            _logger.LogDebug("DebouncedFileWatcher is disposed; not watching {Root}.", root);
            return;
        }

        FileSystemWatcher? replaced = null;
        lock (_rootLock)
        {
            if (IsDisposed)
            {
                _logger.LogDebug("DebouncedFileWatcher is disposed; not watching {Root}.", root);
                return;
            }

            var watcher = CreateWatcher(root);
            _roots.TryGetValue(root, out replaced);
            _roots[root] = watcher;
        }

        replaced?.Dispose();
    }

    // Disposes every watcher.
    internal void ClearRoots()
    {
        List<FileSystemWatcher> taken;
        lock (_rootLock)
        {
            taken = _roots.Values.ToList();
            _roots.Clear();
        }

        foreach (var watcher in taken)
        {
            watcher.Dispose();
        }
    }

    // Disposes the watchers of roots not in keep; the kept ones run on, so no event is missed for them.
    internal void RemoveRootsExcept(IReadOnlyCollection<string> keep)
    {
        var wanted = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
        var taken = new List<FileSystemWatcher>();
        lock (_rootLock)
        {
            foreach (var root in _roots.Keys.Where(r => !wanted.Contains(r)).ToList())
            {
                taken.Add(_roots[root]);
                _roots.Remove(root);
            }
        }

        foreach (var watcher in taken)
        {
            watcher.Dispose();
        }
    }

    // Re-arms the debounce with options.Debounce (trailing edge).
    internal void Arm() => Arm(_options.Debounce);

    internal void Arm(TimeSpan delay)
    {
        if (IsDisposed)
        {
            return;
        }

        try
        {
            _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Disposed between the check and the call: nothing to arm.
        }
    }

    // Atomic read-and-clear of the latched faults.
    internal WatcherFaults TakeFaults()
    {
        var bits = Interlocked.Exchange(ref _faults, 0);
        return new WatcherFaults((bits & OverflowedBit) != 0, (bits & ErroredBit) != 0);
    }

    // ORs the given bits back in (a retry or busy path that did not consume them).
    internal void RestoreFaults(WatcherFaults faults)
    {
        var bits = (faults.Overflowed ? OverflowedBit : 0) | (faults.Errored ? ErroredBit : 0);
        if (bits != 0)
        {
            Interlocked.Or(ref _faults, bits);
        }
    }

    internal void RaiseEventForTest(FileSystemEventArgs e) => HandleEvent(e);

    // Runs the error handler for the root's current watcher; a null or unknown root latches and arms only.
    internal void RaiseErrorForTest(Exception ex, string? root = null)
    {
        FileSystemWatcher? current = null;
        if (root is not null)
        {
            lock (_rootLock)
            {
                _roots.TryGetValue(root, out current);
            }
        }

        HandleError(ex, root, current);
    }

    // Non-blocking: later events and Arm calls are ignored. Timer first, then the watchers.
    // A plain timer Dispose() does not wait for an already-running elapsed callback to finish, so that callback
    // can still run concurrently with (or after) the consumer's own disposal. Blocking here on the callback's
    // completion (the Dispose(WaitHandle) overload) was tried, but that wait is unbounded on workspace write
    // lock contention the callback is waiting on -> if the lock is held by slow, unrelated work (an LLM
    // round-trip, a build) when Dispose() runs, it hangs silently. See
    // docs/current/project_dispose_waithandle_deadlock_found.md. The consumer's callback guards its own
    // release against ObjectDisposedException, which closes the crash without Dispose() ever blocking.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _timer.Dispose();
        ClearRoots();
    }

    // Caller holds the root-map lock (or is the only user of the result).
    private FileSystemWatcher CreateWatcher(string root)
    {
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = _options.IncludeSubdirectories,
            NotifyFilter = _options.NotifyFilter,
            InternalBufferSize = _options.BufferSize,
        };
        try
        {
            watcher.Filters.Clear();
            foreach (var pattern in _options.Patterns)
            {
                watcher.Filters.Add(pattern);
            }

            watcher.Changed += OnFileSystemEvent;
            watcher.Created += OnFileSystemEvent;
            watcher.Deleted += OnFileSystemEvent;
            watcher.Renamed += OnFileSystemEvent;
            watcher.Error += (_, e) => HandleError(e.GetException(), root, watcher);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e) => HandleEvent(e);

    private void HandleEvent(FileSystemEventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        // The old name of a rename is emitted like a delete, also when the new name is not watched (Foo.cs -> Foo.txt).
        if (e is RenamedEventArgs renamed && IsWatched(renamed.OldFullPath)
            && _accept(new WatchedFileEvent(renamed.OldFullPath, WatchedFileEventKind.RenamedFrom)))
        {
            Arm();
        }

        if (!IsWatched(e.FullPath))
        {
            return;
        }

        var kind = e.ChangeType switch
        {
            WatcherChangeTypes.Created => WatchedFileEventKind.Created,
            WatcherChangeTypes.Deleted => WatchedFileEventKind.Deleted,
            WatcherChangeTypes.Renamed => WatchedFileEventKind.Renamed,
            _ => WatchedFileEventKind.Changed,
        };
        if (_accept(new WatchedFileEvent(e.FullPath, kind)))
        {
            Arm();
        }
    }

    // Extension gate, then the ignored-directory gate (before any I/O: bin/obj output floods the watcher).
    private bool IsWatched(string path)
        => _extensions.Contains(Path.GetExtension(path))
           && !WatcherPathFilters.IsIgnoredPath(path, _options.IgnoredDirectoryNames);

    // FileSystemWatcher has a fixed-size internal buffer; a burst of changes arriving faster
    // than we can drain them (bulk git checkout, a codetransform touching hundreds of files, etc.)
    // overflows it and the OS silently drops the events -> Changed/Created/Deleted/Renamed
    // simply never fire for them. Without this handler that loss was invisible: the consumer
    // would keep serving whatever it last had, forever, with no drift recorded and nothing to
    // reconcile. We don't know which files were affected, so -> same as a .sln change -> latch both
    // fault bits so the consumer forces a full reload rather than silently continuing on stale content.
    private void HandleError(Exception ex, string? root, FileSystemWatcher? source)
    {
        if (IsDisposed)
        {
            return;
        }

        if (_logger.IsEnabled(LogLevel.Error))
        {
            _logger.LogError(ex, "FileSystemWatcher error - file change notifications may have been lost. Forcing a full solution reload. Root: {Root}", root);
        }

        // Both bits, as before: any error takes the full reload.
        Interlocked.Or(ref _faults, OverflowedBit | ErroredBit);
        Arm();

        if (ex is InternalBufferOverflowException || root is null || source is null)
        {
            return;
        }

        RestartRoot(root, source);
    }

    // Re-creates the watcher for the root, once per error event, only if the map still holds the instance that raised it.
    private void RestartRoot(string root, FileSystemWatcher source)
    {
        FileSystemWatcher? old = null;
        Exception? failure = null;
        lock (_rootLock)
        {
            if (IsDisposed || !_roots.TryGetValue(root, out var current) || !ReferenceEquals(current, source))
            {
                return;
            }

            old = current;
            try
            {
                _roots[root] = CreateWatcher(root);
                Interlocked.Increment(ref _restarts);
            }
            catch (Exception ex)
            {
                _roots.Remove(root);
                failure = ex;
            }
        }

        old.Dispose();
        if (failure is not null && _logger.IsEnabled(LogLevel.Error))
        {
            _logger.LogError(failure, "FileSystemWatcher for {Root} could not be restarted; changes under it are not detected until the next solution load.", root);
        }
    }

    // async void by necessity (timer callback): nothing may escape.
    private async void OnTimerFired(object? state)
    {
        if (IsDisposed)
        {
            return;
        }

        try
        {
            await _onDebounceElapsed().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    _logger.LogError(ex, "Debounce-elapsed callback failed.");
                }
            }
            catch
            {
                // A logger failure must not crash the process from an async void.
            }
        }
    }
}
