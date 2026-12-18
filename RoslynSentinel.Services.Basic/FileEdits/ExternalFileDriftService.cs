using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// Inspects and clears external file drift (Status, List, Acknowledge) and resolves an open scoped-operation ledger
/// (LedgerList, LedgerFix, LedgerRelease). Returns the result text; a refusal throws <see cref="InvalidArgumentException"/>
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

    /// <summary>Runs one operation and returns its result text.</summary>
    public string ExternalFileDrift(ExternalFileDriftOperation operation, string? files, ExternalFileDriftAcknowledgeScope acknowledgeScope, string? entryIds)
    {
        if (operation != ExternalFileDriftOperation.LedgerFix && !string.IsNullOrWhiteSpace(entryIds))
        {
            throw new InvalidArgumentException("entryIds is only used with operation: LedgerFix; nothing changed.");
        }

        if (operation == ExternalFileDriftOperation.Acknowledge)
        {
            return AcknowledgeDrift(_workspaceManager, files, acknowledgeScope);
        }

        if (!string.IsNullOrWhiteSpace(files) || acknowledgeScope == ExternalFileDriftAcknowledgeScope.ConfirmAll)
        {
            throw new InvalidArgumentException("files and acknowledgeScope are only used with operation: Acknowledge; nothing changed.");
        }

        if (operation is ExternalFileDriftOperation.LedgerList or ExternalFileDriftOperation.LedgerFix or ExternalFileDriftOperation.LedgerRelease)
        {
            // Same instance MoveMember opens the ledger on; the ScopedOperationLedgerEngine registered in DI is a different object.
            return Ledger(_workspaceManager as IScopedOperationLedger, operation, entryIds);
        }

        var current = _workspaceManager.GetExternalFileChanges();

        if (operation == ExternalFileDriftOperation.Status)
        {
            var summary = current.Count > 0 ? $" ({DriftMessages.SummarizeFiles(current)})" : string.Empty;
            // TODO: ExternalFileDrift Status prints SessionHalted=IsSessionHalted(), which is always False now (dead-latch cleanup), while the tool description says it is true only after an unrecoverable breaker trip; drop the field or fix the description.
            return $"SessionHalted={_workspaceManager.IsSessionHalted()}; tracked external changes: {current.Count}{summary}.";
        }

        if (operation == ExternalFileDriftOperation.List)
        {
            return current.Count == 0
                ? "No tracked external file changes."
                : string.Join(Environment.NewLine, current);
        }

        throw new InvalidArgumentException($"Unknown operation '{operation}'. Valid operations: Status, List, Acknowledge, LedgerList, LedgerFix, LedgerRelease.");
    }

    /// <summary>
    /// Core of operation Acknowledge, taking the health reporter as a parameter so tests can seed drift with a stub
    /// instead of a real file-watcher round trip. Returns the cleared-summary text; every refusal throws
    /// (<see cref="InvalidArgumentException"/>, or <see cref="NotFoundException"/> when a named file matches no tracked change).
    /// </summary>
    public static string AcknowledgeDrift(IWorkspaceHealthReporter health, string? files, ExternalFileDriftAcknowledgeScope scope)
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
            health.ClearSessionHalt();

            var cleared = $"Cleared {all.Count} tracked external file change(s)";
            if (all.Count > 0)
            {
                cleared += $": {DriftMessages.SummarizeFiles(all)}";
            }
            cleared += " from the drift list.";
            return cleared;
        }

        if (!hasFiles)
        {
            var tracked = health.GetExternalFileChanges();
            // TODO: tool-name hint in a service (Phase 5 moves ToolCallHint lines to the tool layer).
            throw new InvalidArgumentException($"Nothing cleared: operation Acknowledge needs one of two things. (1) files = the files you reviewed with {ToolCallHint.Call("ExternalFileDrift", ("operation", "List"))}, keeping acknowledgeScope at its default ConfirmWithListedFiles, to clear only those files; or (2) acknowledgeScope = ConfirmAll with no files, to clear every tracked change. "
                + $"Tracked changes: {DriftMessages.SummarizeFiles(tracked)}.");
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
            throw new NotFoundException(UnmatchedDriftNamesText(unmatched, current, partial: false), MissingTargetKinds.Operation);
        }

        if (matched.Count == 0)
        {
            // TODO: tool-name hint in a service (Phase 5 moves ToolCallHint lines to the tool layer).
            throw new NotFoundException($"Nothing cleared: files named no entries (the list held only blank names). Tracked changes: {DriftMessages.SummarizeFiles(current)}. {ToolCallHint.Call("ExternalFileDrift", ("operation", "List"))} lists the full paths.", MissingTargetKinds.Operation);
        }

        health.ClearExternalFileChanges(matched);
        health.ClearSessionHalt();
        var remaining = health.GetExternalFileChanges();

        var message = $"Cleared {matched.Count}: {DriftMessages.SummarizeFiles(matched)} from the drift list.";
        if (remaining.Count > 0)
        {
            message += $" {remaining.Count} file(s) remain listed: {DriftMessages.SummarizeFiles(remaining)}.";
        }

        if (unmatched.Count > 0)
        {
            message += " " + UnmatchedDriftNamesText(unmatched, remaining, partial: true);
        }

        return message;
    }

    // Facts for Acknowledge names that match no tracked change: the names, how matching works, ranked tracked names
    // (file-name similarity, top 3 per name) with a prefilled retry or the no-similar-name fact, and the List option.
    // partial: true means other names were cleared, so the lead reads "Not cleared" instead of "Nothing cleared".
    private static string UnmatchedDriftNamesText(IReadOnlyList<string> unmatched, IReadOnlyList<string> current, bool partial)
    {
        var trackedNames = current.Select(p => Path.GetFileName(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var lead = partial ? "Not cleared" : "Nothing cleared";
        var parts = new List<string>
        {
            $"{lead}: '{string.Join("', '", unmatched)}' match no tracked change (names and relative paths are compared ignoring case; {current.Count} change(s) tracked)."
        };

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
        // TODO: tool-name hint in a service (Phase 5 moves ToolCallHint lines to the tool layer).
        parts.Add($"{ToolCallHint.Call("ExternalFileDrift", ("operation", "List"))} lists the full paths.");
        return string.Join(" ", parts);
    }

    // Facts for LedgerFix ids that match no open entry: the ids, ranked entry ids with a prefilled retry or the
    // no-similar-id fact, the unresolved ids, and the LedgerList option.
    private static string UnknownLedgerIdsText(IReadOnlyList<string> unknown, IReadOnlyList<LedgerEntryBase> entries, string listCall)
    {
        var allIds = entries.Select(e => e.EntryId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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

        parts.Add($"Unresolved ids: {BoundedIds(entries.Where(e => !e.IsFixed).Select(e => e.EntryId))}. {listCall} shows the details.");
        return string.Join(" ", parts);
    }

    /// <summary>
    /// Core of operation LedgerList | LedgerFix | LedgerRelease. <paramref name="ledger"/> is the live ledger (the workspace
    /// manager MoveMember opens it on); null means this workspace manager has none.
    /// </summary>
    public static string Ledger(IScopedOperationLedger? ledger, ExternalFileDriftOperation operation, string? entryIds)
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

    private static string LedgerList(IScopedOperationLedger ledger)
    {
        var entries = ledger.GetOpenEntries();
        if (entries.Count == 0)
        {
            return "Ledger: none open.";
        }

        var unresolved = entries.Where(e => !e.IsFixed).ToList();
        // Unresolved first so the cap never hides the entries that still block writes.
        var ordered = unresolved.Concat(entries.Where(e => e.IsFixed)).ToList();

        var lines = new List<string>
        {
            $"Ledger open for '{ledger.OpenOperationName}' (opened by change {ledger.OpeningChangeId ?? "unknown"}): {entries.Count} entries, {unresolved.Count} unresolved."
        };
        lines.AddRange(ordered.Take(LedgerListCap).Select(LedgerEntryLine));
        if (ordered.Count > LedgerListCap)
        {
            lines.Add($"... {ordered.Count - LedgerListCap} more");
        }

        var release = LedgerMessages.ReleaseCall();
        lines.Add(unresolved.Count > 0
            ? $"Next: after fixing the call site(s), {LedgerMessages.FixCall(unresolved[0].EntryId)}; or abandon the ledger with {release}."
            : $"Next: every entry is fixed; {release} to close the ledger.");
        return string.Join(Environment.NewLine, lines);
    }

    private static string LedgerEntryLine(LedgerEntryBase entry)
    {
        var parts = new List<string?> { entry.EntryId, $"{entry.FilePath}:{entry.Line}", entry.IsFixed ? "fixed" : "unresolved" };
        if (entry is CallSiteLedgerEntry callSite)
        {
            parts.Add(callSite.BrokenExpression);
            parts.Add(callSite.Status.ToString());
            parts.Add(callSite.BlockReason);
            parts.Add(callSite.SuggestedFix);
        }

        // One line per entry: collapse any line breaks inside an expression or reason.
        return string.Join(" | ", parts
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => string.Join(' ', p!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
    }

    private static string BoundedIds(IEnumerable<string> ids)
    {
        var list = ids.ToList();
        var shown = string.Join(", ", list.Take(LedgerIdListCap));
        return list.Count > LedgerIdListCap ? $"{shown} (+{list.Count - LedgerIdListCap} more)" : shown;
    }

    private static string LedgerFix(IScopedOperationLedger ledger, string? entryIds)
    {
        var listCall = LedgerMessages.ListCall();
        if (string.IsNullOrWhiteSpace(entryIds))
        {
            throw new InvalidArgumentException($"Nothing changed: operation LedgerFix needs entryIds (CSV or JSON array). Get them with {listCall}.");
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
            throw new NotFoundException(UnknownLedgerIdsText(unknown, entries, listCall), MissingTargetKinds.Operation);
        }

        if (resolved.Count == 0)
        {
            throw new InvalidArgumentException($"Nothing changed: entryIds named no entries. Get them with {listCall}.");
        }

        ledger.RecordFix(resolved, "operator");
        var released = ledger.TryRelease();
        if (released)
        {
            return $"Marked {resolved.Count} entry(ies) fixed (not re-verified against the source). 0 unresolved remain; ledger released, unrelated writes are allowed again.";
        }

        var remaining = ledger.GetOpenEntries().Where(e => !e.IsFixed).ToList();
        return $"Marked {resolved.Count} entry(ies) fixed (not re-verified against the source). {remaining.Count} unresolved remain; ledger still open. Next: {listCall}.";
    }

    private static string LedgerRelease(IScopedOperationLedger ledger)
    {
        var operationName = ledger.OpenOperationName;
        if (operationName is null && ledger.GetOpenEntries().Count == 0)
        {
            return "Ledger: none open; nothing changed.";
        }

        var abandoned = ledger.ForceRelease();
        return abandoned == 0
            ? $"Released the ledger for '{operationName}'; it had no unresolved entries."
            : $"Released the ledger for '{operationName}': {abandoned} unresolved entry(ies) were abandoned and the affected files may not compile.";
    }
}
