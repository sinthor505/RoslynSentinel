using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using RoslynSentinel.Common.Paths;
using System;
using System.IO;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: stateful helper (not a data carrier); it owns the content-hash and BOM baseline maps.
internal sealed class FileBaseline
{
    // Content-hash baseline: path (normalized via FilePathWrapper) -> hash of the content the server last wrote or loaded.
    // Read by the watcher thread and written by the chokepoint and load paths, so both maps are concurrent.
    private readonly ConcurrentDictionary<FilePathWrapper, string> _hashes = new();

    // BOM tracking: path -> whether the file has a UTF-8 BOM, used to preserve it when the server rewrites the file.
    // A hash and a BOM are recorded by separate calls: there is no cross-map atomicity (no site needs it).
    private readonly ConcurrentDictionary<FilePathWrapper, bool> _bomPresence = new();

    // Expected-write registry: path -> the content the server is about to write (or "" for a delete) and when it was recorded.
    // The watcher treats an event within EchoWindow whose on-disk content matches as the echo of our own write.
    // Entries are never consumed on read; they age out via PruneExpired.
    private readonly ConcurrentDictionary<FilePathWrapper, ExpectedWrite> _expectedWrites = new();

    private readonly TimeProvider _time;

    private readonly IFileSystem _fileSystem;

    internal sealed record ExpectedWrite(DateTime Timestamp, string Content);

    // How long after a recorded write an event still counts as its echo. An entry whose age is exactly the window is neither fresh nor pruned.
    internal static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(5);

    internal FileBaseline(TimeProvider? time = null, IFileSystem? fileSystem = null)
    {
        _time = time ?? TimeProvider.System;
        _fileSystem = fileSystem ?? DiskFileSystem.Instance;
    }

    // Record-before-write: "" for a delete, the content as a disk read returns it for a write, original-or-empty for a rollback.
    internal void ExpectWrite(FilePathWrapper path, string content) =>
        _expectedWrites[path] = new ExpectedWrite(_time.GetUtcNow().UtcDateTime, content);

    // Fresh means age < EchoWindow (strict).
    internal bool TryGetFreshExpectedWrite(FilePathWrapper path, [MaybeNullWhen(false)] out ExpectedWrite entry)
    {
        if (_expectedWrites.TryGetValue(path, out var found) && (_time.GetUtcNow().UtcDateTime - found.Timestamp) < EchoWindow)
        {
            entry = found;
            return true;
        }

        entry = null;
        return false;
    }

    // ── Content-hash baseline gate (layered in FRONT of the older path-key/timestamp check
    // below -> see _fileBaseline's declaration-site comment for why both exist) ──────────
    // Only meaningful for Changed/Created, which have real on-disk content to compare;
    // Renamed/Deleted fall through to the older check unchanged, same as that check already
    // treats them specially.
    internal bool IsOwnWriteEcho(string fullPath, WatcherChangeTypes changeType, Func<string, bool> isUnchangedTrackedDocument, ILogger logger)
    {
        if (changeType is WatcherChangeTypes.Changed or WatcherChangeTypes.Created)
        {
            var hashKey = PathKeys.Of(fullPath);
            if (TryGetHash(hashKey, out var recordedHash))
            {
                try
                {
                    if (FilePathLock.IsLocked(fullPath))
                    {
                        // Write in flight for this exact path -> same race the older check guards
                        // against below; skip the verification read rather than race the writer's
                        // open handle.
                        return true;
                    }

                    // Throws here are common if the watcher checks are fill in response to the server writing it, and does not indicate a problem. The exception will be caught and handled.
                    var onDiskContent = _fileSystem.FileExists(fullPath) ? _fileSystem.ReadAllTextShared(fullPath) : null;
                    var onDiskHash = onDiskContent is null ? null : WorkspaceFileContent.ComputeContentHash(onDiskContent);
                    if (logger.IsEnabled(LogLevel.Debug))
                    {
                        logger.LogDebug(
                            "Drift hash check for {PathKey}: recorded={RecordedHash} onDisk={OnDiskHash} match={Match}",
                            hashKey, recordedHash, onDiskHash ?? "(missing)", onDiskHash == recordedHash);
                    }
                    if (onDiskHash == recordedHash)
                    {
                        // Hash-confirmed no-op or echo of our own write -> never flag as drift,
                        // regardless of what the older path-key/timestamp check below would decide.
                        return true;
                    }
                }
                catch (IOException)
                {
                    // Locked/being written concurrently -> can't verify; assume it's our own write
                    // in progress rather than false-positive an external edit, matching the older
                    // check's identical fallback below.
                    return true;
                }
            }
            else if (changeType is WatcherChangeTypes.Changed && isUnchangedTrackedDocument(fullPath))
            {
                // No baseline hash (so the gate above could not run), but the file is a workspace
                // document whose in-memory text already equals the disk -> a timestamp-only touch, not
                // drift. Deliberately NOT recording a baseline here: a first event cannot tell a real
                // edit from a touch. Created/Deleted/Renamed and non-document files keep flagging.
                return true;
            }
        }

        // Ignore files written by ApplyProposedChangesAsync -> they are already reflected in
        // the in-memory workspace and a redundant reload would hold the workspace write lock for tens of
        // seconds, starving every other caller. Path+timing alone isn't enough to tell our own
        // write apart from a human editing the same file within the suppression window, so we
        // also verify the on-disk content still matches what we wrote (Changed/Created events);
        // Renamed always falls through as real (no content to compare, and always someone else's
        // action -> nothing in this codebase renames a tracked file directly outside a rename-shaped
        // multi-file apply that writes both paths' *content*, not a rename). Deleted gets its own
        // narrower check just below, for a genuine tracked delete via deletePaths.
        if (TryGetFreshExpectedWrite(PathKeys.Of(fullPath), out var recordedChange))
        {
            if (changeType is WatcherChangeTypes.Deleted && recordedChange.Content.Length == 0 && !_fileSystem.FileExists(fullPath))
            {
                // Our own tracked delete (ApplyProposedChangesAsync's deletePaths branch records
                // an empty-string sentinel before deleting -> see its call site). Content can't be
                // compared the way Changed/Created is, but "we just deleted this path ourselves,
                // recently, and it's still gone" is unambiguous enough to suppress without a false
                // positive risk that matters here -> unlike Changed/Created, nothing else could have
                // legitimately produced a content match to check against for a delete.
                return true;
            }
            else if (changeType is WatcherChangeTypes.Renamed or WatcherChangeTypes.Deleted)
            {
                // Fall through -> treat as a real external change.
            }
            else if (FilePathLock.IsLocked(fullPath))
            {
                // A write to this exact path is still in flight -> reading now would race the
                // writer's open handle. Skip the verification read entirely rather than let it
                // throw; this is our own write in progress, not a false-positive external edit.
                return true;
            }
            else
            {
                try
                {
                    var onDiskContent = _fileSystem.FileExists(fullPath) ? _fileSystem.ReadAllTextShared(fullPath) : null;
                    if (onDiskContent == recordedChange.Content)
                    {
                        return true;
                    }
                }
                catch (IOException)
                {
                    // File locked/being written concurrently -> can't verify, assume it's our
                    // own write in progress rather than false-positive an external edit.
                    return true;
                }
            }
        }

        return false;
    }

    // Removes entries with Timestamp < now - EchoWindow (strict).
    internal void PruneExpired()
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - EchoWindow;
        foreach (var key in _expectedWrites.Keys.ToList())
        {
            if (_expectedWrites.TryGetValue(key, out var entry) && entry.Timestamp < cutoff)
            {
                _expectedWrites.TryRemove(key, out _);
            }
        }
    }

    internal void RecordHash(FilePathWrapper path, string hash) => _hashes[path] = hash;

    internal void RecordBom(FilePathWrapper path, bool hasBom) => _bomPresence[path] = hasBom;

    // Removes the hash only; the BOM entry stays, so restoring a deleted file keeps its BOM.
    internal void RemoveHash(FilePathWrapper path) => _hashes.TryRemove(path, out _);

    internal bool TryGetHash(FilePathWrapper path, [MaybeNullWhen(false)] out string hash) => _hashes.TryGetValue(path, out hash);

    // A missing entry means the BOM state is unknown.
    internal bool TryGetBom(FilePathWrapper path, out bool hasBom) => _bomPresence.TryGetValue(path, out hasBom);

    // Clears both maps (a reload rebuilds them wholesale).
    internal void Clear()
    {
        _hashes.Clear();
        _bomPresence.Clear();
    }

    // Test seam: clears the hashes only, leaving the BOM entries.
    internal void ClearHashesForTest() => _hashes.Clear();
}
