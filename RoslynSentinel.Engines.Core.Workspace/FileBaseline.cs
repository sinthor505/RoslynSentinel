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
