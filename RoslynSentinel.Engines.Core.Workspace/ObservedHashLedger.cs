using System.Collections.Concurrent;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

internal sealed class ObservedHashLedger : IObservedContentLedger
{
    // Observed-content ledger: what each agent was last shown per file (SHA-256). NOT the scoped
    // operation ledger and NOT the edit attribution ledger. Not cleared on reload, because the
    // comparison is by content.
    private readonly ConcurrentDictionary<(string AgentKey, FilePathWrapper Path), string> _observedHashes = new();

    private static string ObservedAgentKey() => OperationContext.Current?.AgentId ?? "";

    public void RecordObserved(FilePathWrapper path, string text) => _observedHashes[(ObservedAgentKey(), path)] = ContentFingerprint.Compute(text);

    internal bool TryGetObservedHash(FilePathWrapper path, out string hash)
    {
        if (_observedHashes.TryGetValue((ObservedAgentKey(), path), out var found))
        {
            hash = found;
            return true;
        }

        hash = "";
        return false;
    }

    // Refreshes the writer's own ledger entry. Update-only by default. Creates the entry only when
    // createIfMissing is true, which the success path passes after the rollback decision (a
    // rolled-back batch creates nothing). The in-loop and rollback refreshes stay update-only.
    internal void RefreshObservedForWriter(FilePathWrapper path, string hash, bool createIfMissing = false)
    {
        var key = (ObservedAgentKey(), path);
        if (_observedHashes.TryGetValue(key, out var existing))
        {
            _observedHashes.TryUpdate(key, hash, existing);
        }
        else if (createIfMissing)
        {
            _observedHashes[key] = hash;
        }
    }

    // A removed path has no content any agent can still be measured against: drop it under every agent key.
    internal void RemoveObservedForAllAgents(FilePathWrapper path)
    {
        foreach (var key in _observedHashes.Keys.Where(k => k.Path.Equals(path)).ToList())
        {
            _observedHashes.TryRemove(key, out _);
        }
    }
}
