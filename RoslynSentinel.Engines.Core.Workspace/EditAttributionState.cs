using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural state holder (owns the attribution ledger and effect index), not a data carrier.
/// <summary>
/// Holds the edit attribution ledger and the edit effect index of one workspace manager and owns the attribution rules:
/// which targets a foreign agent wrote after a call started, how a write is recorded in the ledger, and when pending
/// edit effects are committed or dropped. It holds no lock and catches nothing; the write chokepoint decides refusals
/// and what a failure costs.
/// </summary>
internal sealed class EditAttributionState : IEditAttributionState
{
    /// <summary>The single live attribution ledger of this state.</summary>
    public EditAttributionLedger EditAttributions { get; private set; } = new();

    /// <summary>The single live edit effect index of this state.</summary>
    public EditEffectIndex EditEffects { get; } = new();

    // Replaces the ledger so a test can make recording throw (same shape as PersistentWorkspaceManager.SetTestEditAttributionLedger).
    internal void SetLedger(EditAttributionLedger ledger)
    {
        EditAttributions = ledger;
    }

    internal IReadOnlyList<ForeignWrite> FindForeignWritesSince(IEnumerable<string> targets, string agentId, long startSeq)
    {
        var hits = new List<ForeignWrite>();
        foreach (var target in targets)
        {
            var latest = EditAttributions.GetLatest(target);
            if (latest is null
                || latest.Seq <= startSeq
                || latest.AgentId is null
                || string.Equals(latest.AgentId, agentId, StringComparison.Ordinal))
            {
                continue;
            }

            hits.Add(new ForeignWrite(target, latest));
        }

        return hits;
    }

    internal void RecordAttributions(DiskWriteResult write, IReadOnlyCollection<FilePathWrapper> deletePaths, IReadOnlyDictionary<string, string?> preImages, OperationContext? context, Func<string, string?> hashAfter)
    {
        foreach (var filePath in write.Succeeded)
        {
            if (write.NoOp.Contains(filePath, PathComparison.Comparer))
            {
                continue;
            }

            if (deletePaths.Any(deleted => PathComparison.Comparer.Equals(deleted, filePath)))
            {
                EditAttributions.Append(filePath, context, EditAttributionOp.Delete, hashAfter: null);
                continue;
            }

            // A failed pre-image read is also null, so that rare case is labelled Create.
            var op = preImages.TryGetValue(filePath, out var preImage) && preImage is null
                ? EditAttributionOp.Create
                : EditAttributionOp.Write;
            EditAttributions.Append(filePath, context, op, hashAfter(filePath));
        }
    }

    internal void CommitEffects(DiskWriteResult write, OperationContext? context)
    {
        if (context is null)
        {
            return;
        }

        var wrote = write.Failed.Count == 0 && write.Succeeded.Any(filePath => !write.NoOp.Contains(filePath, PathComparison.Comparer));
        if (!wrote)
        {
            context.TakePendingEffects();
            return;
        }

        context.CommitPendingEffects(EditEffects);
    }
}
