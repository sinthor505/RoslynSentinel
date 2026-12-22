using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using RoslynSentinel.Common.Paths;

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

    internal sealed record ExpectedWrite(DateTime Timestamp, string Content);

    // How long after a recorded write an event still counts as its echo. An entry whose age is exactly the window is neither fresh nor pruned.
    internal static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(5);

    internal FileBaseline(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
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
