using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.WorkspaceManagement;
using RoslynSentinel.Services.Basic.WorkspaceManagement;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// Inspects and clears external file drift (Status, List, Acknowledge) and resolves an open scoped-operation ledger
/// (LedgerList, LedgerFix, LedgerRelease). Returns a typed result; a refusal throws <see cref="InvalidArgumentException"/>
/// or <see cref="NotFoundException"/>.
/// </summary>
public class ExternalFileDriftService
{
    private const int LedgerListCap = 50;
    private const int LedgerIdListCap = 10;

    private readonly IWorkspaceManager _workspaceManager;

    public ExternalFileDriftService(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>Runs one operation and returns its result.</summary>
    public ExternalFileDriftResult ExternalFileDrift(ExternalFileDriftOperation operation, string? files, ExternalFileDriftAcknowledgeScope acknowledgeScope, string? entryIds)
    {
        if (operation != ExternalFileDriftOperation.LedgerFix && !string.IsNullOrWhiteSpace(entryIds))
        {
            throw new InvalidArgumentException("entryIds is only used with operation: LedgerFix; nothing changed.");
        }

        if (operation == ExternalFileDriftOperation.Acknowledge)
        {
            return AcknowledgeDrift(_workspaceManager.Drift, files, acknowledgeScope);
        }

        if (!string.IsNullOrWhiteSpace(files) || acknowledgeScope == ExternalFileDriftAcknowledgeScope.ConfirmAll)
        {
            throw new InvalidArgumentException("files and acknowledgeScope are only used with operation: Acknowledge; nothing changed.");
        }

        if (operation is ExternalFileDriftOperation.LedgerList or ExternalFileDriftOperation.LedgerFix or ExternalFileDriftOperation.LedgerRelease)
        {
            // The manager's OperationLedger is the same object MoveMember opens the ledger on and DI resolves.
            return Ledger(_workspaceManager.OperationLedger, operation, entryIds);
        }

        if (operation is ExternalFileDriftOperation.Status or ExternalFileDriftOperation.List)
        {
            return new ExternalFileDriftResult { Operation = operation, TrackedFiles = [.. _workspaceManager.Drift.GetExternalFileChanges()] };
        }

        throw new InvalidArgumentException($"Unknown operation '{operation}'. Valid operations: Status, List, Acknowledge, LedgerList, LedgerFix, LedgerRelease.");
    }

    /// <summary>
    /// Core of operation Acknowledge, taking the drift role as a parameter so tests can seed drift with a stub
    /// instead of a real file-watcher round trip. Every refusal throws
    /// (<see cref="InvalidArgumentException"/>, or <see cref="NotFoundException"/> when a named file matches no tracked change).
    /// </summary>
    public static ExternalFileDriftResult AcknowledgeDrift(IWorkspaceDrift health, string? files, ExternalFileDriftAcknowledgeScope scope)
    {
        var hasFiles = !string.IsNullOrWhiteSpace(files);

        if (scope == ExternalFileDriftAcknowledgeScope.ConfirmAll)
        {
            if (hasFiles)
            {
                throw new InvalidArgumentException("Nothing cleared: acknowledgeScope ConfirmAll clears every tracked external change and cannot be combined with files. Either omit files (to clear all) or pass files with acknowledgeScope ConfirmWithListedFiles (to clear only those).");
            }

            var all = new List<string>(health.GetExternalFileChanges());
            health.ClearExternalFileChanges();

            return new ExternalFileDriftResult
            {
                Operation = ExternalFileDriftOperation.Acknowledge,
                ClearedFiles = all,
                TrackedFiles = [.. health.GetExternalFileChanges()]
            };
        }

        if (!hasFiles)
        {
            var tracked = health.GetExternalFileChanges();
            throw new InvalidArgumentException("Nothing cleared: operation Acknowledge needs one of two things. (1) files = the files you reviewed with operation List, keeping acknowledgeScope at its default ConfirmWithListedFiles, to clear only those files; or (2) acknowledgeScope = ConfirmAll with no files, to clear every tracked change. "
                + $"Tracked changes: {DriftMessages.SummarizeFiles(tracked)}.")
            {
                Facts = [new DriftHint(DriftHintKey.ListFiles), new DriftHint(DriftHintKey.AcknowledgeAll)]
            };
        }

        var requested = DelimitedListParser.ParseStringOrJsonArrayToList(files, out var parseError);
        if (parseError != null)
        {
            throw new InvalidArgumentException(parseError);
        }

        if (requested == null)
        {
            throw new InvalidArgumentException(parseError ?? "Failed to parse files list.");
        }

        var current = health.GetExternalFileChanges();
        DriftMessages.ResolveSelection(current, requested, out var matched, out var unmatched);

        if (matched.Count == 0 && unmatched.Count > 0)
        {
            // Kind Operation is unmapped: error policy and wire output stay as before; the old Refused(NotFound) rows carried no kind.
            throw new NotFoundException(UnmatchedDriftNamesText(unmatched, current), MissingTargetKinds.Operation)
            {
                Facts = UnmatchedDriftNamesFacts(unmatched, current)
            };
        }

        if (matched.Count == 0)
        {
            throw new NotFoundException($"Nothing cleared: files named no entries (the list held only blank names). Tracked changes: {DriftMessages.SummarizeFiles(current)}.", MissingTargetKinds.Operation)
            {
                Facts = [new DriftHint(DriftHintKey.ListFiles)]
            };
        }

        health.ClearExternalFileChanges(matched);
        var remaining = health.GetExternalFileChanges();

        return new ExternalFileDriftResult
        {
            Operation = ExternalFileDriftOperation.Acknowledge,
            ClearedFiles = matched,
            TrackedFiles = [.. remaining],
            UnmatchedNames = unmatched,
            Facts = unmatched.Count > 0 ? UnmatchedDriftNamesFacts(unmatched, remaining) : []
        };
    }

    // Refusal text for Acknowledge names that match no tracked change: the names, how matching works and the ranked
    // tracked names (file-name similarity, top 3 per name) or the no-similar-name fact.
    private static string UnmatchedDriftNamesText(IReadOnlyList<string> unmatched, IReadOnlyList<string> current)
    {
        var parts = new List<string>
        {
            $"Nothing cleared: '{string.Join("', '", unmatched)}' match no tracked change (names and relative paths are compared ignoring case; {current.Count} change(s) tracked)."
        };

        var trackedNames = TrackedNames(current);
        foreach (var token in unmatched)
        {
            var candidates = NameCandidates.Rank(Path.GetFileName(token), trackedNames, n => n);
            if (candidates.Count == 0)
            {
                parts.Add($"No tracked change has a name similar to '{token}'.");
                continue;
            }

            foreach (var candidate in candidates)
            {
                parts.Add($"Did you mean '{candidate.Item}'? Retry with files: '{candidate.Item}'.");
            }
        }

        parts.Add($"Tracked changes: {DriftMessages.SummarizeFiles(current)}.");
        return string.Join(" ", parts);
    }

    // One ready retry per ranked tracked name, then the List option.
    private static IReadOnlyList<IEngineHint> UnmatchedDriftNamesFacts(IReadOnlyList<string> unmatched, IReadOnlyList<string> current)
    {
        var trackedNames = TrackedNames(current);
        var facts = new List<IEngineHint>();
        foreach (var token in unmatched)
        {
            facts.AddRange(NameCandidates.Rank(Path.GetFileName(token), trackedNames, n => n)
                .Select(candidate => (IEngineHint)new RetryInputsHint(new Dictionary<string, string> { ["files"] = candidate.Item }, [])));
        }

        facts.Add(new DriftHint(DriftHintKey.ListFiles));
        return facts;
    }

    private static List<string> TrackedNames(IReadOnlyList<string> current) =>
        current.Select(p => Path.GetFileName(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Refusal text for LedgerFix ids that match no open entry: the ids, ranked entry ids or the no-similar-id fact,
    // and the unresolved ids.
    private static string UnknownLedgerIdsText(IReadOnlyList<string> unknown, IReadOnlyList<LedgerEntryBase> entries)
    {
        var allIds = DistinctEntryIds(entries);
        var parts = new List<string>
        {
            $"Nothing changed: unknown entry id(s) {BoundedIds(unknown)} (ids are compared ignoring case; the open ledger holds {allIds.Count} entries)."
        };

        foreach (var id in unknown)
        {
            var candidates = NameCandidates.Rank(id, allIds, n => n);
            if (candidates.Count == 0)
            {
                parts.Add($"No ledger entry has an id similar to '{id}'.");
                continue;
            }

            foreach (var candidate in candidates)
            {
                parts.Add($"Did you mean '{candidate.Item}'? Retry with entryIds: '{candidate.Item}'.");
            }
        }

        parts.Add($"Unresolved ids: {BoundedIds(entries.Where(e => !e.IsFixed).Select(e => e.EntryId))}.");
        return string.Join(" ", parts);
    }

    // One ready retry per ranked entry id, then the LedgerList option.
    private static IReadOnlyList<IEngineHint> UnknownLedgerIdsFacts(IReadOnlyList<string> unknown, IReadOnlyList<LedgerEntryBase> entries)
    {
        var allIds = DistinctEntryIds(entries);
        var facts = new List<IEngineHint>();
        foreach (var id in unknown)
        {
            facts.AddRange(NameCandidates.Rank(id, allIds, n => n)
                .Select(candidate => (IEngineHint)new RetryInputsHint(new Dictionary<string, string> { ["entryIds"] = candidate.Item }, [])));
        }

        facts.Add(new LedgerHint(LedgerHintKey.List));
        return facts;
    }

    private static List<string> DistinctEntryIds(IReadOnlyList<LedgerEntryBase> entries) =>
        entries.Select(e => e.EntryId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Core of operation LedgerList | LedgerFix | LedgerRelease. <paramref name="ledger"/> is the live ledger (the workspace
    /// manager MoveMember opens it on); null means this workspace manager has none.
    /// </summary>
    public static ExternalFileDriftResult Ledger(IScopedOperationLedger? ledger, ExternalFileDriftOperation operation, string? entryIds)
    {
        if (ledger is null)
        {
            throw new InvalidArgumentException("ledger not available on this workspace manager; nothing changed.");
        }

        return operation switch
        {
            ExternalFileDriftOperation.LedgerList => LedgerList(ledger),
            ExternalFileDriftOperation.LedgerFix => LedgerFix(ledger, entryIds),
            ExternalFileDriftOperation.LedgerRelease => LedgerRelease(ledger),
            _ => throw new InvalidArgumentException($"'{operation}' is not a ledger operation; nothing changed.")
        };
    }

    private static ExternalFileDriftResult LedgerList(IScopedOperationLedger ledger)
    {
        var entries = ledger.GetOpenEntries();
        if (entries.Count == 0)
        {
            return new ExternalFileDriftResult { Operation = ExternalFileDriftOperation.LedgerList };
        }

        var unresolved = entries.Where(e => !e.IsFixed).ToList();
        // Unresolved first so the cap never hides the entries that still block writes.
        var ordered = unresolved.Concat(entries.Where(e => e.IsFixed)).ToList();

        IReadOnlyList<IEngineHint> facts = unresolved.Count > 0
            ? [new LedgerHint(LedgerHintKey.Fix, unresolved[0].EntryId), new LedgerHint(LedgerHintKey.Release)]
            : [new LedgerHint(LedgerHintKey.Release)];

        return new ExternalFileDriftResult
        {
            Operation = ExternalFileDriftOperation.LedgerList,
            LedgerOperation = ledger.OpenOperationName,
            OpeningChangeId = ledger.OpeningChangeId,
            LedgerEntries = ordered.Take(LedgerListCap).ToList(),
            LedgerEntryTotal = entries.Count,
            UnresolvedCount = unresolved.Count,
            Facts = facts
        };
    }

    private static string BoundedIds(IEnumerable<string> ids)
    {
        var list = ids.ToList();
        var shown = string.Join(", ", list.Take(LedgerIdListCap));
        return list.Count > LedgerIdListCap ? $"{shown} (+{list.Count - LedgerIdListCap} more)" : shown;
    }

    private static ExternalFileDriftResult LedgerFix(IScopedOperationLedger ledger, string? entryIds)
    {
        if (string.IsNullOrWhiteSpace(entryIds))
        {
            throw new InvalidArgumentException("Nothing changed: operation LedgerFix needs entryIds (CSV or JSON array).")
            {
                Facts = [new LedgerHint(LedgerHintKey.List)]
            };
        }

        var requested = DelimitedListParser.ParseStringOrJsonArrayToList(entryIds, out var parseError);
        if (parseError != null || requested == null)
        {
            throw new InvalidArgumentException(parseError ?? "Failed to parse entryIds list.");
        }

        var entries = ledger.GetOpenEntries();
        if (entries.Count == 0)
        {
            throw new NotFoundException("Nothing changed: no ledger is open.", MissingTargetKinds.Operation);
        }

        var known = entries.ToDictionary(e => e.EntryId, e => e.EntryId, StringComparer.OrdinalIgnoreCase);
        var resolved = new List<string>();
        var unknown = new List<string>();
        foreach (var token in requested.Select(t => t.Trim()).Where(t => t.Length > 0))
        {
            if (known.TryGetValue(token, out var id))
            {
                resolved.Add(id);
            }
            else
            {
                unknown.Add(token);
            }
        }

        if (unknown.Count > 0)
        {
            throw new NotFoundException(UnknownLedgerIdsText(unknown, entries), MissingTargetKinds.Operation)
            {
                Facts = UnknownLedgerIdsFacts(unknown, entries)
            };
        }

        if (resolved.Count == 0)
        {
            throw new InvalidArgumentException("Nothing changed: entryIds named no entries.")
            {
                Facts = [new LedgerHint(LedgerHintKey.List)]
            };
        }

        var operationName = ledger.OpenOperationName;
        var openingChangeId = ledger.OpeningChangeId;
        ledger.RecordFix(resolved, "operator");
        var released = ledger.TryRelease();
        var remaining = released ? 0 : ledger.GetOpenEntries().Count(e => !e.IsFixed);

        return new ExternalFileDriftResult
        {
            Operation = ExternalFileDriftOperation.LedgerFix,
            LedgerOperation = operationName,
            OpeningChangeId = openingChangeId,
            MarkedFixedCount = resolved.Count,
            Caveat = resolved.Count > 0 ? "Entries marked fixed were not re-verified against the source." : null,
            UnresolvedCount = remaining,
            LedgerReleased = released,
            Facts = released ? [] : [new LedgerHint(LedgerHintKey.List)]
        };
    }

    private static ExternalFileDriftResult LedgerRelease(IScopedOperationLedger ledger)
    {
        var operationName = ledger.OpenOperationName;
        if (operationName is null && ledger.GetOpenEntries().Count == 0)
        {
            return new ExternalFileDriftResult { Operation = ExternalFileDriftOperation.LedgerRelease };
        }

        var openingChangeId = ledger.OpeningChangeId;
        var abandoned = ledger.ForceRelease();
        return new ExternalFileDriftResult
        {
            Operation = ExternalFileDriftOperation.LedgerRelease,
            LedgerOperation = operationName,
            OpeningChangeId = openingChangeId,
            AbandonedCount = abandoned,
            Caveat = abandoned > 0 ? "The affected files may not compile." : null,
            LedgerReleased = true
        };
    }
}
