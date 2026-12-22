using System.Collections.Concurrent;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural state helper (a concurrent set of paths awaiting a fold), not a data carrier.
internal sealed class PendingFoldQueue
{
    // Paths the watcher saw change that are not yet folded into the workspace. A set: the value is unused.
    // Keyed by FilePathWrapper, so spelling and casing variants of one path are one entry.
    private readonly ConcurrentDictionary<FilePathWrapper, byte> _paths = new();

    internal bool IsEmpty => _paths.IsEmpty;

    internal bool Contains(FilePathWrapper path) => _paths.ContainsKey(path);

    // Idempotent.
    internal void Enqueue(FilePathWrapper path) => _paths[path] = 0;

    // Non-removing copy of the current entries; the order is unspecified.
    internal IReadOnlyList<FilePathWrapper> Snapshot() => _paths.Keys.ToList();

    // Removes only the listed paths; all other entries stay, and a path already gone is a no-op.
    internal void Remove(IEnumerable<FilePathWrapper> paths)
    {
        foreach (var path in paths)
        {
            _paths.TryRemove(path, out _);
        }
    }

    // Puts paths back after a failed or deferred fold.
    internal void Requeue(IEnumerable<FilePathWrapper> paths)
    {
        foreach (var path in paths)
        {
            _paths.TryAdd(path, 0);
        }
    }
}
