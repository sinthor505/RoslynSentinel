using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Drift role of the workspace manager: the drift-list members and the file watcher's accept logic.
/// The drift list is also cleared by <see cref="SolutionLoader"/> on a full reload.
/// </summary>
internal sealed class WorkspaceDriftTracker(WorkspaceKernel kernel, DriftList driftList, PendingFoldQueue pendingFolds, FileBaseline fileBaseline, ILogger logger) : IWorkspaceDrift
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly DriftList _driftList = driftList;
    private readonly PendingFoldQueue _pendingFolds = pendingFolds;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly ILogger _logger = logger;

    /// <summary>
    /// Returns a list of files that have been modified externally since the last sync.
    /// </summary>
    public List<string> GetExternalFileChanges()
    {
        return _driftList.Snapshot();
    }

    /// <summary>
    /// Clears the drift list, indicating the AI has acknowledged and synced with disk.
    /// </summary>
    public void ClearExternalFileChanges()
    {
        _driftList.Clear();
    }

    /// <summary>
    /// Clears only the specified paths from the external-file-change list; other drift entries remain.
    /// Paths are matched by their canonical FilePathWrapper form (PathKeys.Of): case-insensitive, and
    /// "/" and "\" spellings are the same path.
    /// </summary>
    public void ClearExternalFileChanges(IReadOnlyCollection<string> paths)
    {
        _driftList.Remove(paths.Select(PathKeys.Of).ToList());
    }

    /// <summary>
    /// Records the current on-disk content of files the server itself wrote outside the write chokepoint
    /// (for example CreateProject's child process) as their hash baseline, then drops them from the drift list.
    /// With the baseline in place, any later watcher event for these paths hash-matches in AcceptWatcherEvent
    /// and is suppressed, so there is no timing race with watcher events that arrive after the writer exits.
    /// Only the listed paths are touched: unrelated drift stays flagged, and the pending-fold queue is left alone so
    /// the debounced reload still picks up what was written.
    /// </summary>
    public void RegisterOwnWrites(IReadOnlyCollection<string> paths)
    {
        foreach (var path in paths)
        {
            if (!_kernel.FileSystem.FileExists(path))
            {
                continue;
            }

            try
            {
                var key = new FilePathWrapper(path);
                _fileBaseline.RecordHash(key, WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(path)));
                if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    _fileBaseline.RecordBom(key, _kernel.FileSystem.HasUtf8Bom(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/unreadable -> leave unbaselined; a watcher event for it will flag as before.
            }
        }

        _driftList.Remove(paths.Select(PathKeys.Of).ToList());
    }

    /// <summary>
    /// Compares every tracked document's in-memory text against the bytes currently on disk.
    /// Unlike <see cref="GetExternalFileChanges"/> (which relies on the FileSystemWatcher and can miss
    /// events under overflow), this reads disk directly, so it also catches drift the watcher
    /// never reported.
    /// </summary>
    public async Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default)
    {
        var solution = _kernel.Solution;
        if (solution is null)
        {
            return [];
        }

        var driftedFiles = new List<string>();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (document.FilePath is null || !_kernel.FileSystem.FileExists(document.FilePath))
            {
                continue;
            }

            string onDiskText;
            try
            {
                onDiskText = await _kernel.FileSystem.ReadAllTextUnlockedAsync(document.FilePath, cancellationToken);
            }
            catch (IOException)
            {
                // File locked/being written concurrently -> skip rather than false-positive.
                continue;
            }

            var inMemoryText = (await document.GetTextAsync(cancellationToken)).ToString();
            if (!WorkspaceFileContent.DocumentTextMatchesDisk(inMemoryText, onDiskText))
            {
                driftedFiles.Add(document.FilePath);
            }
        }

        return driftedFiles;
    }

    // The accept predicate the file watcher calls for each event that passed its extension and ignored-directory gates
    // (runs on the watcher thread). True queues the path for the next fold, flags drift and arms the debounce; false is an
    // own-write echo. The helper never arms the timer itself for a false.
    internal bool AcceptWatcherEvent(WatchedFileEvent e)
    {
        // The old name of a rename is queued like a delete, also when the new name is not watched (Foo.cs -> Foo.txt): the
        // fold drops its document and baseline, or refolds it if a safe-save re-created the file before the debounce.
        if (e.Kind == WatchedFileEventKind.RenamedFrom)
        {
            QueueExternalChange(PathKeys.Of(e.FullPath));
            return true;
        }

        var changeType = e.Kind switch
        {
            WatchedFileEventKind.Renamed => WatcherChangeTypes.Renamed,
            WatchedFileEventKind.Deleted => WatcherChangeTypes.Deleted,
            WatchedFileEventKind.Created => WatcherChangeTypes.Created,
            _ => WatcherChangeTypes.Changed,
        };

        if (_fileBaseline.IsOwnWriteEcho(e.FullPath, changeType, IsTrackedDocumentUnchangedOnDisk, _logger))
        {
            return false;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(
                "Flagging external drift for {PathKey} (ChangeType={ChangeType}) - hash gate found no recorded baseline or a mismatch, falling through to path-key/timestamp tracking.",
                e.FullPath, changeType);
        }

        QueueExternalChange(PathKeys.Of(e.FullPath));
        return true;
    }

    // Queues a watcher-seen change for the next fold and flags it as drift; the file watcher arms the debounce.
    private void QueueExternalChange(FilePathWrapper path)
    {
        _pendingFolds.Enqueue(path);
        _driftList.Add(path);
    }

    // Watcher-side check for a Changed event on a path with NO recorded baseline hash: true only when
    // the path is a CurrentSolution document whose ALREADY-MATERIALIZED text equals the file on disk,
    // i.e. a timestamp-only touch (nothing to reload, nothing to refuse a write over). Every doubt
    // returns false so the caller falls back to flagging: not a document (.csproj/.slnx), text not
    // materialized (an unloaded FileTextLoader would just re-read disk and always look equal), file
    // locked/missing/unreadable.
    private bool IsTrackedDocumentUnchangedOnDisk(string fullPath)
    {
        try
        {
            var solution = _kernel.Solution;
            if (solution is null || FilePathLock.IsLocked(fullPath) || !_kernel.FileSystem.FileExists(fullPath))
            {
                return false;
            }

            var documentId = solution.GetDocumentIdsWithFilePath(fullPath).FirstOrDefault();
            if (documentId is null || solution.GetDocument(documentId) is not { } document || !document.TryGetText(out var inMemoryText))
            {
                return false;
            }

            return WorkspaceFileContent.DocumentTextMatchesDisk(inMemoryText.ToString(), _kernel.FileSystem.ReadAllTextShared(fullPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
