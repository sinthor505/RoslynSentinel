using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

internal sealed class DriftList
{
    // Paths flagged as changed outside the server (external drift). Guarded by _gate: the watcher thread and
    // RegisterOwnWrites run outside the kernel lock. Keyed by FilePathWrapper, so "/" and "\" spellings and
    // casing variants of one path are one entry.
    private readonly object _gate = new();
    private readonly HashSet<FilePathWrapper> _paths = new();

    internal void Add(FilePathWrapper path)
    {
        lock (_gate)
        {
            _paths.Add(path);
        }
    }

    // Canonical (Absolute) strings of the current entries; the order is unspecified.
    internal List<string> Snapshot()
    {
        lock (_gate)
        {
            return _paths.Select(p => p.Absolute).ToList();
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _paths.Clear();
        }
    }

    // Removes only the listed paths; all other entries stay.
    internal void Remove(IReadOnlyCollection<FilePathWrapper> paths)
    {
        lock (_gate)
        {
            foreach (var path in paths)
            {
                _paths.Remove(path);
            }
        }
    }
}
