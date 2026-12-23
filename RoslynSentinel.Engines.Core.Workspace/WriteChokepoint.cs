using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>One write call to the chokepoint: the changes and the options the PWM forwarder collected.</summary>
// TODO: WriteRequest.Progress is never read; drop it with the IWorkspaceMutator parameter
internal sealed record WriteRequest(
    Dictionary<FilePathWrapper, string> Changes,
    int RetryCount,
    bool ValidateChanges,
    bool RollbackOnPartialFailure,
    IProgress<EngineProgress>? Progress,
    IReadOnlyCollection<FilePathWrapper> DeletePaths,
    bool ExactRestore,
    string? OperationLabel,
    StaleReadPolicy StaleReadPolicy,
    bool Verbatim);

/// <summary>Per-call mutable working state of one chokepoint write (never returned or serialized).</summary>
internal sealed class WriteAttempt(WriteRequest request)
{
    internal WriteRequest Request { get; } = request;

    internal DiagnosticReport? ValidationReport { get; set; }

    internal List<FilePathWrapper> UnobservedTargets { get; } = [];

    internal List<OtherDataItem> FoldFindings { get; } = [];

    internal IReadOnlyList<OtherDataItem> EolFindings { get; set; } = [];
}

/// <summary>What the disk steps of one write did: deletes, writes, rollback.</summary>
internal sealed class DiskWriteResult
{
    internal List<string> Succeeded { get; } = [];

    internal List<string> NoOp { get; } = [];

    internal Dictionary<FilePathWrapper, string> Failed { get; } = [];

    internal List<string> RolledBack { get; } = [];

    internal List<string> RollbackFailed { get; } = [];

    internal Dictionary<string, string?> PostImages { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal List<string> CreatedFiles { get; } = [];
}

/// <summary>
/// Control flow inside <see cref="WriteChokepoint"/> only: a guard throws it to refuse the write. It is caught in
/// <c>ApplyCoreAsync</c> and never thrown past it; deliberately not a <c>SentinelException</c>.
/// </summary>
internal sealed class WriteRefusedException(ApplyChangesResult result) : Exception("The write chokepoint refused the change; the refusal is in Result.")
{
    internal ApplyChangesResult Result { get; } = result;
}

/// <summary>The single write path of a workspace: guards, disk steps, attribution and the in-memory fold.</summary>
internal sealed class WriteChokepoint(
    WorkspaceKernel kernel,
    FileBaseline fileBaseline,
    ObservedHashLedger observedLedger,
    WorkspaceLoadTracker loadTracker,
    EditAttributionState editAttribution,
    EolPrePass eolPrePass,
    OpenerTrackingLedger ledger,
    UnrecoverableCircuitBreaker unrecoverableBreaker,
    DocumentFolder folder,
    ReloadCoordinator coordinator,
    Func<Action?> afterWriteLockAcquired,
    Func<Action?> afterWriteLeaseDispose,
    Func<Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>?> postWriteFoldOverride,
    ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly ObservedHashLedger _observedLedger = observedLedger;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly EditAttributionState _editAttribution = editAttribution;
    private readonly EolPrePass _eolPrePass = eolPrePass;
    private readonly OpenerTrackingLedger _ledger = ledger;
    private readonly UnrecoverableCircuitBreaker _unrecoverableBreaker = unrecoverableBreaker;
    private readonly DocumentFolder _folder = folder;
    private readonly ReloadCoordinator _coordinator = coordinator;
    // Read at each call (the PWM test hooks are set after construction).
    private readonly Func<Action?> _afterWriteLockAcquired = afterWriteLockAcquired;
    private readonly Func<Action?> _afterWriteLeaseDispose = afterWriteLeaseDispose;
    private readonly Func<Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>?> _postWriteFoldOverride = postWriteFoldOverride;
    private readonly ILogger _logger = logger;

    private readonly ConcurrentDictionary<FilePathWrapper, string> _failedChangesCache = new();

    /// <summary>Builds the refusal result of the write chokepoint: IsError true, nothing written. The extras default to the values the early refusals used.</summary>
    private static ApplyChangesResult Refuse(
        string? code,
        string summary,
        Dictionary<FilePathWrapper, string> failedFiles,
        bool workspaceInSync = false,
        int workspaceVersion = 0,
        IReadOnlyDictionary<string, string?>? preImages = null,
        DiagnosticReport? validationResult = null,
        IReadOnlyList<IEngineHint>? facts = null)
        => new(
            true,
            [],
            failedFiles,
            summary,
            WorkspaceInSync: workspaceInSync,
            WorkspaceVersion: workspaceVersion,
            PreImages: preImages,
            ValidationResult: validationResult,
            RefusalCode: code)
        {
            Facts = facts ?? []
        };

    // At most this many files of one refusal get a re-read fact.
    private const int MaxRereadFacts = 3;

    private static IReadOnlyList<IEngineHint> RereadFacts(IEnumerable<FilePathWrapper> files)
        => [.. files.Take(MaxRereadFacts).Select(file => new ReadTargetHint((string)file))];

    private static string DescribeWriter(EditAttribution entry) =>
    $"agent '{entry.AgentId}'"
    + (string.IsNullOrEmpty(entry.AgentType) ? string.Empty : $" ({entry.AgentType})")
    + $" via {entry.Tool ?? "an unknown tool"} at {entry.UtcTime:HH:mm:ss}Z"
    + (string.IsNullOrEmpty(entry.Reason) ? string.Empty : $": \"{entry.Reason}\"");

    private EolPrePassResult ComputeEolPrePass(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<string, string?> preImages,
        bool exactRestore,
        string? operationLabel,
        bool verbatim = false)
        => _eolPrePass.ComputeEolPrePass(changes, preImages, exactRestore, operationLabel, verbatim);

    /// <summary>
    /// Builds the info finding reported when a batch wrote existing files this agent never read, so the stale-read guard could not check them.
    /// </summary>
    private static OtherDataItem BuildUnobservedTargetFinding(IReadOnlyList<FilePathWrapper> targets)
    {
        var message = $"{targets.Count} target file(s) were changed without this agent having read them first, so staleness could not be checked: {string.Join(", ", targets.Select(t => Path.GetFileName((string)t)))}. A concurrent change is detected for a file that was read before it is edited.";
        return new OtherDataItem("WriteChokepoint", message, FindingSeverity.Info) { Fact = new ReadTargetHint((string)targets[0]) };
    }

    private static int CountLines(string text)
    {
        int count = 1;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Refuses a batch when a different agent wrote one of its targets after the current call started (see
    /// <see cref="EditAttributionLedger"/>). Returns null when the write may proceed. A check failure is logged and the
    /// write proceeds, so this check never blocks a write on its own.
    /// </summary>
    // TODO: P7 - state is on EditAttributionState; guard logic needs Refuse and RereadFacts
    private ApplyChangesResult? CheckConcurrentEditConflict(WorkspaceWriteScope scope, IEnumerable<string> targets, bool exactRestore)
    {
        try
        {
            // Undo restores a pre-image rather than a new agent edit; a later step handles it.
            if (exactRestore)
            {
                return null;
            }

            var ctx = OperationContext.Current;
            if (ctx is null || ctx.AgentId is null)
            {
                return null;
            }

            var conflicts = new Dictionary<FilePathWrapper, string>();
            string? firstPath = null;
            foreach (var target in targets)
            {
                var latest = _editAttribution.EditAttributions.GetLatest(target);
                if (latest is null
                    || latest.Seq <= ctx.StartSeq
                    || latest.AgentId is null
                    || string.Equals(latest.AgentId, ctx.AgentId, StringComparison.Ordinal))
                {
                    continue;
                }

                var writer = "Written by " + DescribeWriter(latest);
                conflicts[(FilePathWrapper)target] = writer;
                firstPath ??= target;
            }

            if (conflicts.Count == 0 || firstPath is null)
            {
                return null;
            }

            var writers = string.Join("; ", conflicts.Values);
            return Refuse(
                FailureCode.ConcurrentEditRefused,
                $"Refused - {conflicts.Count} target file(s) were changed by another agent after this call started; nothing was written. " +
                $"{writers}. Next: re-read the changed file(s), check that your change still applies, then retry. " +
                "If your change conflicts with the other agent's slice, stop and report to your dispatcher with a line starting MULTI-AGENT: and the writer named above.",
                conflicts,
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                facts: RereadFacts(conflicts.Keys));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Concurrent edit check failed; the write proceeds.");
            }

            return null;
        }
    }

    /// <summary>
    /// A call's compile gate ran against the solution as it stood then. When a different known agent has written since the call
    /// started, this re-runs the gate against the current solution. It runs inside the lock, so the compile holds up other writers, and
    /// only when such a write exists. Returns null when the write may proceed. A check failure is logged and the write proceeds,
    /// so this check never blocks a write on its own.
    /// </summary>
    // TODO: P7 - state is on EditAttributionState; guard logic needs Refuse and RereadFacts
    private async Task<ApplyChangesResult?> RevalidateAfterForeignWriteAsync(WorkspaceWriteScope scope, IReadOnlyDictionary<FilePathWrapper, string> changes, IReadOnlyCollection<FilePathWrapper> deletePaths, bool exactRestore, CancellationToken cancellationToken)
    {
        try
        {
            var ctx = OperationContext.Current;
            if (exactRestore || ctx is not { AgentId: { } agentId, GatePassed: true } || _kernel.Solution is null)
            {
                return null;
            }

            var writer = _editAttribution.EditAttributions.LatestForeignSince(ctx.StartSeq, agentId);
            if (writer is null)
            {
                return null;
            }

            var report = await ValidationEngine.ValidateChangesAsync(_kernel.Solution, changes, (ctx.GateRemovePaths ?? []).Concat(deletePaths).ToList(), cancellationToken);
            if (!report.IsError || report.Diagnostics.Count == 0)
            {
                return null;
            }

            var first = report.Diagnostics[0];
            var why = $"{DescribeWriter(writer)} wrote while this call was running";
            return Refuse(
                FailureCode.ConcurrentEditRefused,
                $"Refused - this change passed its compile check, but {why}, and it now introduces {report.Diagnostics.Count} new compiler error(s); nothing was written. " +
                $"First: {first.Id} in {Path.GetFileName((string)first.FilePath)}:{first.StartLine}: {first.Message} " +
                "Next: re-read the files involved, update your change, then retry. " +
                "If your change conflicts with the other agent's slice, stop and report to your dispatcher with a line starting MULTI-AGENT: and the writer named above.",
                changes.Keys.ToDictionary(path => path, _ => why),
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                validationResult: report,
                facts: RereadFacts(changes.Keys));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Re-validation after another agent's write failed; the write proceeds.");
            }

            return null;
        }
    }

    // Commits the call's pending edit effects to the effect index when this write stands: something was really written (not only no-op
    // files), nothing failed, and the rollback decision did not undo it (a rollback clears `succeeded`). Otherwise the pending effects are
    // dropped. This takes no lock and does no I/O. The change id is not known here (the
    // callers mint it after this method returns), so the effects enter the index without one and the blob writer stamps them
    // (ToolCallContext.StampCommittedEffects). Never fails the write.
    // TODO: P7 - state is on EditAttributionState; guard logic needs Refuse and RereadFacts
    private void CommitEditEffects(WorkspaceWriteScope scope, List<string> succeeded, List<string> noOp, bool noFailures)
    {
        try
        {
            var context = OperationContext.Current;
            if (context is null)
            {
                return;
            }

            var wrote = noFailures && succeeded.Any(filePath => !noOp.Contains(filePath, PathComparison.Comparer));
            if (!wrote)
            {
                context.TakePendingEffects();
                return;
            }

            context.CommitPendingEffects(_editAttribution.EditEffects);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit effect commit failed; the write itself succeeded.");
            }
        }
    }

    // Records this batch in the edit attribution ledger. Never fails the write: the files are
    // already on disk, so a recording problem only costs attribution. No-op files are in `succeeded` but were not written;
    // recording them would make a later writer look like it conflicts with a write that never happened.
    // TODO: P7 - state is on EditAttributionState; guard logic needs Refuse and RereadFacts
    private void RecordEditAttributions(
        WorkspaceWriteScope scope,
        List<string> succeeded,
        List<string> noOp,
        IReadOnlyCollection<FilePathWrapper> deletePaths,
        Dictionary<string, string?> preImages)
    {
        try
        {
            var context = OperationContext.Current;
            foreach (var filePath in succeeded)
            {
                if (noOp.Contains(filePath, PathComparison.Comparer))
                {
                    continue;
                }

                if (deletePaths.Any(deleted => PathComparison.Comparer.Equals(deleted, filePath)))
                {
                    _editAttribution.EditAttributions.Append(filePath, context, EditAttributionOp.Delete, hashAfter: null);
                    continue;
                }

                // A failed pre-image read is also null, so that rare case is labelled Create.
                var op = preImages.TryGetValue(filePath, out var preImage) && preImage is null
                    ? EditAttributionOp.Create
                    : EditAttributionOp.Write;
                _fileBaseline.TryGetHash(filePath, out var hashAfter);
                _editAttribution.EditAttributions.Append(filePath, context, op, hashAfter);
            }
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit attribution recording failed; the write itself succeeded.");
            }
        }
    }

    // Fold-pending guard (non-latching). Runs only under the held workspace write lock. A target whose in-memory text differs from its
    // disk pre-image (beyond the BOM/EOL/trailing-whitespace trivia FoldComparison converges) is folded once from disk and
    // refused with FoldPending; a path already refused since its last fold proceeds with a Warning finding instead.
    // No-op rule: a target whose proposed content equals its disk pre-image (ordinal) is folded inline and never refused.
    private async Task<ApplyChangesResult?> CheckFoldPendingAsync(WorkspaceWriteScope scope, IEnumerable<FilePathWrapper> targets, Dictionary<string, string?> preImages, IReadOnlyDictionary<FilePathWrapper, string> proposed, DiagnosticReport? validationReport, List<OtherDataItem> foldFindings, CancellationToken cancellationToken)
    {
        var refuse = new List<FilePathWrapper>();
        var foldInline = new List<FilePathWrapper>();
        foreach (var target in targets.Distinct())
        {
            var solution = _kernel.Solution;
            var documentId = solution?.GetDocumentIdsWithFilePath(target).FirstOrDefault();
            if (solution is null || documentId is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
            var fileName = Path.GetFileName((string)target);
            switch (FoldComparison.Compare(diskText, memoryText))
            {
                case FoldComparisonOutcome.Converged:
                    foldFindings.Add(new OtherDataItem("WriteChokepoint", $"{fileName}: the in-memory text and the disk text differ only by a BOM, line endings or trailing whitespace; treated as converged.", FindingSeverity.Info));
                    break;
                case FoldComparisonOutcome.Mismatch:
                    if (proposed.TryGetValue(target, out var proposedText) && string.Equals(proposedText, diskText, StringComparison.Ordinal))
                    {
                        foldInline.Add(target);
                    }
                    else if (_loadTracker.IsFoldRefused(target))
                    {
                        // TODO: kernel SolutionFilePath() would replace this hand-written CurrentSolution?.FilePath ?? SolutionPath
                        foldFindings.Add(new OtherDataItem("WriteChokepoint", $"{fileName} still differs from disk after a fold; the write proceeded against the in-memory text. Reloading the solution rebuilds the in-memory text from disk.", FindingSeverity.Warning)
                        {
                            Fact = new WorkspaceReloadHint(_kernel.Solution?.FilePath ?? _kernel.SolutionPath)
                        });
                    }
                    else
                    {
                        refuse.Add(target);
                    }
                    break;
            }
        }

        if (refuse.Count == 0 && foldInline.Count == 0)
        {
            return null;
        }

        // Fold the no-op and refused files from disk now (the lock is already held) so the retry sees the fresh text.
        await _folder.ApplyInMemoryDocumentUpdatesAsync(scope, refuse.Concat(foldInline).Select(p => (string)p).ToList(), CancellationToken.None);
        _kernel.BumpVersion(scope);
        if (refuse.Count == 0)
        {
            return null;
        }

        // Re-compare after the fold. Marking must follow the fold, because WorkspaceLoadTracker.NoteFileFolded clears the marker.
        var refused = new Dictionary<FilePathWrapper, string>();
        foreach (var target in refuse)
        {
            refused[target] = WriteRefusalText.FoldPendingReason;
            var solution = _kernel.Solution;
            var documentId = solution?.GetDocumentIdsWithFilePath(target).FirstOrDefault();
            if (solution is null || documentId is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
            if (FoldComparison.Compare(diskText, memoryText) == FoldComparisonOutcome.Mismatch)
            {
                _loadTracker.MarkFoldRefused(target);
            }
        }

        return Refuse(
            FailureCode.FoldPending,
            $"{FailureCode.FoldPending}: {refused.Count} target file(s) are changing on disk; nothing was written. Next: retry the same call in a moment.",
            refused,
            workspaceInSync: true,
            workspaceVersion: _kernel.Version,
            preImages: preImages,
            validationResult: validationReport);
    }

    internal async Task<ApplyChangesResult> ApplyAsync(WriteRequest request, CancellationToken cancellationToken)
    {
        try
        {
            // Waits (bounded by Lease.MaxWait) only while ANOTHER flow holds the edge-gate lease; a no-op otherwise. Holds no workspace lock.
            var leaseWait = await _loadTracker.Lease.WaitForOtherHolderAsync(cancellationToken);
            var applied = await ApplyCoreAsync(request, cancellationToken);
            return leaseWait is { } waitResult ? waitResult.AppendFindingTo(applied) : applied;
        }
        finally
        {
            // The core commits the call's pending edit effects (CommitEditEffects) only when a write stands. Anything still pending here
            // belongs to a refused, failed, rolled-back, partially failed or no-op apply (or one that threw), so it is dropped, never
            // left for a later apply in the same call to commit.
            OperationContext.Current?.TakePendingEffects();
        }
    }

    /// <summary>
    /// Attempts to re-write files that failed in previous attempts using cached content.
    /// </summary>
    internal async Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles, int retryCount, CancellationToken cancellationToken)
    {
        var toRetry = new DocumentChangeSet();

        if (specificFiles == null || specificFiles.Count == 0)
        {
            foreach (var kvp in _failedChangesCache)
            {
                toRetry[kvp.Key] = kvp.Value;
            }
        }
        else
        {
            foreach (var file in specificFiles)
            {
                if (_failedChangesCache.TryGetValue(file, out var content))
                {
                    toRetry[file] = content;
                }
            }
        }

        if (toRetry.Count == 0)
        {
            return new ApplyChangesResult(true, new List<string>(), new Dictionary<FilePathWrapper, string>(), "No matching failed changes found in cache to retry. Nothing was written.", RefusalCode: FailureCode.NotFound);
        }

        // TODO: RetryFailedChangesAsync does not pass its cancellation token to the apply call
        return await ApplyAsync(new WriteRequest(toRetry, retryCount, false, false, null, [], false, null, StaleReadPolicy.None, false), default);
    }

    // The chokepoint body; see ApplyProposedChangesAsync, the public wrapper, for the contract.
    private async Task<ApplyChangesResult> ApplyCoreAsync(WriteRequest request, CancellationToken cancellationToken)
    {
        var changes = request.Changes;
        var retryCount = request.RetryCount;
        var validateChanges = request.ValidateChanges;
        var rollbackOnPartialFailure = request.RollbackOnPartialFailure;
        var deletePaths = request.DeletePaths;
        var exactRestore = request.ExactRestore;
        var operationLabel = request.OperationLabel;
        var staleReadPolicy = request.StaleReadPolicy;
        var verbatim = request.Verbatim;

        // A long single tool call (batch edits) keeps resetting the idle clock at every write.
        ServerActivityTracker.Shared.Touch();

        // Unrecoverable blob-integrity halt (see IUnrecoverableBreaker), checked first. It has no reset. Enforced here, at the
        // write chokepoint every .cs mutation routes through, rather than from a list of mutating
        // tool names in the request filter: a name list would silently omit any tool added later,
        // which is the same forget-a-call-site mode this whole change exists to close. Read-only
        // tools never reach this method, so they stay available with nothing to maintain.
        // The request filter adds a matching IsError at the protocol level; this is the guarantee.
        string? unrecoverableHalt = _unrecoverableBreaker.StateMessage();
        if (unrecoverableHalt is not null)
        {
            throw new SessionHaltedException(unrecoverableHalt) { Facts = _unrecoverableBreaker.Facts };
        }

        // A failed reload leaves the loaded solution possibly out of sync with disk, so refuse source
        // edits until a reload succeeds. Structural targets stay allowed so the file that broke the
        // reload can be repaired. exactRestore (undo) is refused too.
        // See docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md slice 3.
        var reloadFailure = _loadTracker.ReloadFailure;
        if (reloadFailure is not null)
        {
            var staleBlocked = changes.Keys.Concat(deletePaths)
                .Where(target => !WorkspaceStaleText.IsStructuralTarget(target))
                .ToList();
            // TODO: kernel SolutionFilePath() would replace this hand-written CurrentSolution?.FilePath ?? SolutionPath
            if (staleBlocked.Count > 0)
            {
                return Refuse(
                    FailureCode.WorkspaceStale,
                    $"Refused - the workspace is stale. {WorkspaceStaleText.Reason(reloadFailure)} {WorkspaceStaleText.Recovery}",
                    staleBlocked.ToDictionary(f => f, _ => "Workspace is stale after a failed reload."),
                    facts: [new WorkspaceReloadHint(_kernel.Solution?.FilePath ?? _kernel.SolutionPath)]);
            }
        }

        // Single-agent opener check: only the agent that opened the open ledger may write (see OpenerTrackingLedger.OpenerConflict).
        if (!exactRestore && _ledger.OpenerConflict() is { } openerConflict)
        {
            return Refuse(
                FailureCode.ScopedLedgerOwnedByOtherAgent,
                $"Refused - {openerConflict}",
                changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => openerConflict));
        }

        // Scoped operation ledger (see docs/current/plans/closed/plan_scoped_operation_ledger.md, Decision 2):
        // while a ledger is open, a target is refused unless it is one of the ledger's own tracked
        // files (IsBlocked deliberately allows those through, since that's exactly where RecordFix's
        // resolving edits must land). Unlike the two halts above, this is scoped to specific files
        // rather than the whole session -> checked per-target, not unconditionally.
        foreach (var target in changes.Keys.Concat(deletePaths))
        {
            if (_ledger.IsBlocked(target, out var ledgerBlockReason))
            {
                return Refuse(
                    FailureCode.ScopedLedgerBlocked,
                    $"Refused - '{Path.GetFileName(target)}' has an open scoped operation ledger entry: {ledgerBlockReason}",
                    new Dictionary<FilePathWrapper, string> { [target] = ledgerBlockReason ?? "Blocked by an open scoped operation ledger entry." },
                    facts: [new LedgerHint(LedgerHintKey.List)]);
            }
        }

        if (deletePaths.Count > 0 && changes.Keys.Any(deletePaths.Contains))
        {
            var overlap = changes.Keys.Where(deletePaths.Contains).ToList();
            return Refuse(
                FailureCode.InvalidArgument,
                $"Refused - {overlap.Count} path(s) appear in both changes and deletePaths: " +
                $"{string.Join(", ", overlap.Select(f => Path.GetFileName(f)))}.",
                overlap.ToDictionary(f => f, _ => "Path given as both a write and a delete target."));
        }

        // External drift no longer halts the session (replaced by per-file protection): drift on a file the agent
        // read or edited is caught per agent by StaleRead (observed-content ledger), and an in-memory document that
        // differs from disk is caught by FoldPending. the drift list is kept for ExternalFileDrift visibility only.

        // Pre-lock validation: compiles an in-memory fork without holding the write lock,
        // consistent with the existing external validate-then-apply pattern.
        DiagnosticReport? validationReport = null;
        if (validateChanges && _kernel.Solution != null)
        {
            // deleted files are dropped from the candidate so a delete that breaks other code is refused before any write
            validationReport = await ValidationEngine.ValidateChangesAsync(_kernel.Solution, changes, deletePaths.Count > 0 ? deletePaths : null, cancellationToken: cancellationToken);
            if (validationReport.IsError)
            {
                return Refuse(
                    null,
                    $"Validation failed with {validationReport.Diagnostics.Count} new error(s); no files written.",
                    [],
                    validationResult: validationReport);
            }

            OperationContext.Current?.MarkGatePassed();
        }

        var scope = await _kernel.EnterWriteAsync(cancellationToken);
        var succeeded = new List<string>();
        var noOp = new List<string>();
        var failed = new Dictionary<FilePathWrapper, string>();
        bool needsFullReload = false;
        bool foldFailed = false;

        // Clear retry cache for this specific batch
        foreach (var key in changes.Keys.Concat(deletePaths))
        {
            _failedChangesCache.TryRemove(key, out _);
        }

        try
        {
            if (_kernel.Solution == null)
            {
                throw new SolutionNotLoadedException("Solution not loaded.");
            }

            // Another agent wrote a target after this call started: refuse the whole batch before any write.
            var conflict = CheckConcurrentEditConflict(scope, changes.Keys.Concat(deletePaths).Select(p => (string)p), exactRestore);
            if (conflict is not null)
            {
                return conflict;
            }

            // Another agent wrote elsewhere while this call ran: the compile gate saw an older solution, so run it again here.
            var revalidation = await RevalidateAfterForeignWriteAsync(scope, changes, deletePaths, exactRestore, cancellationToken);
            if (revalidation is not null)
            {
                return revalidation;
            }

            // Cross-process write lock (OS level, FileShare.None) so a second server process writing the same
            // solution is refused here instead of racing us. Rules: (a) the workspace write lock is always taken first, then
            // this lock, never the reverse; (b) the FileStream lock is NOT re-entrant, so it is taken only at this
            // entry point - ApplyInMemoryDocumentUpdatesAsync must never take it; (c) it is never held across compile
            // validation (above, before the workspace write lock) or a full MSBuild reload (the background reload in finally runs
            // after release). Accepted gap: the blob write happens after this method returns, so it is not covered.
            var lockRoot = _kernel.WriteLockRoot();
            if (lockRoot is not null)
            {
                var lockCtx = OperationContext.Current;
                var lockHolder = new WriteLockHolder(lockCtx?.SessionId, lockCtx?.AgentId, lockCtx?.OperationName ?? operationLabel, lockCtx?.Reason, DateTime.UtcNow);
                var lockAcquired = await scope.AcquireOsLockAsync(lockHolder, _kernel.WriteLockOptions.ChokepointWait, cancellationToken);
                if (!lockAcquired.Acquired)
                {
                    var busy = lockAcquired.BusyMessage();
                    return Refuse(
                        FailureCode.WriteLockBusy,
                        $"{FailureCode.WriteLockBusy}: {busy}",
                        changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => busy));
                }
                _afterWriteLockAcquired()?.Invoke();
            }

            // ── Pre-image capture ─────────────────────────────────────────────
            // Read every file BEFORE writing. null means the file did not previously
            // exist (undo should delete it rather than restore content).
            // Must run inside the lock and before the first write.
            var preImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            // Keys whose pre-image read returned null without throwing, i.e. the file did not exist. A failed read
            // also leaves preImages[key] null, so null alone cannot tell absent from unreadable: the catch block
            // below leaves this set alone, so a file that may exist is never reported as created.
            var missingBeforeWrite = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in changes.Keys.Concat(deletePaths))
            {
                try
                {
                    var preImage = await FileIoHelper.ReadAllTextIfExistsAsync(key, cancellationToken);
                    preImages[key] = preImage;
                    if (preImage is null && changes.ContainsKey(key) && !deletePaths.Contains(key))
                    {
                        missingBeforeWrite.Add(key);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Cannot read pre-image -> log and record null so the caller knows undo
                    // for this specific file is unavailable, but do not abort the whole batch.
                    preImages[key] = null;
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("Pre-image capture failed for {FilePathWrapper}: {Message}", key, ex.Message);
                    }
                }
            }

            // Targets written without a prior read by this agent; reported as an info finding on success.
            var unobservedTargets = new List<FilePathWrapper>();

            // Stale-read guard (observed-content ledger): refuse the whole batch, non-latching, when a target this agent has read
            // changed since (in memory or on disk). Targets without a ledger entry are allowed. exactRestore (UndoChange) is exempt.
            if (staleReadPolicy != StaleReadPolicy.None && !exactRestore)
            {
                var staleFiles = new Dictionary<FilePathWrapper, string>();
                foreach (var target in changes.Keys.Concat(deletePaths))
                {
                    if (!_observedLedger.TryGetObservedHash(target, out var observedHash))
                    {
                        // unobserved target: allowed, but reported as a finding when it exists on disk (a new file cannot have been read)
                        if (staleReadPolicy == StaleReadPolicy.RefuseIfObservedStale && preImages.TryGetValue(target, out var unobservedDiskText) && unobservedDiskText is not null)
                        {
                            unobservedTargets.Add(target);
                        }
                        continue;
                    }

                    // null = file missing or unreadable: counts as stale
                    preImages.TryGetValue(target, out var diskText);
                    var diskMatches = diskText is not null && ContentFingerprint.Compute(diskText) == observedHash;

                    // no document: disk-only comparison
                    var memoryDocumentId = _kernel.Solution.GetDocumentIdsWithFilePath(target).FirstOrDefault();
                    var memoryMatches = true;
                    if (memoryDocumentId is not null)
                    {
                        var memoryText = (await _kernel.Solution.GetDocument(memoryDocumentId)!.GetTextAsync(cancellationToken)).ToString();
                        memoryMatches = ContentFingerprint.Compute(memoryText) == observedHash;
                    }

                    if (!diskMatches || !memoryMatches)
                    {
                        staleFiles[target] = diskMatches ? "changed in the workspace since you last read it" : "changed on disk since you last read it";
                    }
                }

                if (staleFiles.Count > 0)
                {
                    return Refuse(
                        FailureCode.StaleRead,
                        $"{FailureCode.StaleRead}: {staleFiles.Count} target file(s) changed after you last read them; nothing was written. {WriteRefusalText.StaleReadNext}",
                        staleFiles,
                        workspaceInSync: true,
                        workspaceVersion: _kernel.Version,
                        preImages: preImages,
                        validationResult: validationReport,
                        facts: RereadFacts(staleFiles.Keys));
                }
            }

            // Fold-pending guard: runs for every policy (deletes included) and before any write or delete, so a target whose
            // in-memory text lags disk is folded and refused rather than written over. StaleRead above takes precedence.
            var foldFindings = new List<OtherDataItem>();
            if (!exactRestore)
            {
                var foldRefusal = await CheckFoldPendingAsync(scope, changes.Keys.Concat(deletePaths), preImages, changes, validationReport, foldFindings, cancellationToken);
                if (foldRefusal is not null)
                {
                    return foldRefusal;
                }
            }

            // Resolver-based EOL pre-pass: computes the bytes to write per file and any attribution findings, and
            // refuses (before any delete or write) only on a non-uniform result.
            var prePass = ComputeEolPrePass(changes, preImages, exactRestore, operationLabel, verbatim);
            if (prePass.Refusal is not null)
            {
                return Refuse(
                    FailureCode.EolChangeRefused,
                    $"{FailureCode.EolChangeRefused}: {prePass.Refusal}",
                    new Dictionary<FilePathWrapper, string> { [(FilePathWrapper)prePass.RefusalFile!] = prePass.Refusal },
                    workspaceInSync: true,
                    workspaceVersion: _kernel.Version,
                    preImages: preImages,
                    validationResult: validationReport);
            }

            var contentsToWrite = prePass.ContentsToWrite;
            var eolFindings = prePass.Findings;

            // BOM state as it is on disk now, read before any delete or write. Only for files the pre-image read found.
            foreach (var target in changes.Keys.Concat(deletePaths))
            {
                if (preImages.TryGetValue(target, out var existingText) && existingText is not null)
                {
                    _fileBaseline.RecordBom(target, WorkspaceFileContent.HasUtf8BomAsync(target));
                }
            }

            // ── Deletes ──────────────────────────────────────────────────────
            // Handled as their own pass, before the write loop below, so a delete failure is
            // tracked the same way a write failure is (failed/succeeded/rollback), and so a
            // deleted path ends up in `succeeded` for ApplyInMemoryDocumentUpdatesAsync -> which
            // already removes the tracked Document for any affected file that no longer exists
            // on disk (originally written for the old half of a rename, but generically correct
            // here too).
            foreach (var filePath in deletePaths)
            {
                _fileBaseline.ExpectWrite(filePath, string.Empty);
                try
                {
                    await FileIoHelper.DeleteAsync(filePath, cancellationToken);
                    succeeded.Add(filePath);
                    _fileBaseline.RemoveHash(filePath);
                    _observedLedger.RemoveObservedForAllAgents(filePath);
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Deleted {FilePathWrapper}", filePath);
                    }
                }
                // TODO: cancellation: rethrowing mid-loop would skip rollbackOnPartialFailure and workspace sync and leave written files on disk; decide cancel-vs-rollback semantics; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
                catch (Exception ex)
                {
                    failed[filePath] = WorkspaceReloadCause.Sanitize(ex.Message);
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Failed to delete {FilePathWrapper}", filePath);
                    }
                }
            }

            // Exact text written per file (post EOL pre-pass). No-op writes, deletes and failed writes get no entry; rollback clears it.
            var postImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var createdFiles = new List<string>();

            foreach (var change in changes)
            {
                var filePath = change.Key;
                var newContent = change.Value;
                bool success = false;
                string lastError = "";

                preImages.TryGetValue(filePath, out var preImage);
                if (preImage == contentsToWrite[filePath])
                {
                    _logger.LogWarning("Skipping no-op write for {FilePathWrapper}: proposed content is identical to existing content.", filePath);
                    Debug.WriteLine($"[WarningDetails] Skipping no-op write for {filePath}: proposed content is identical to existing content.");
                    succeeded.Add(filePath);
                    noOp.Add(filePath);
                    continue;
                }

                // Dev diagnostic only: measure how far this write's content diverges from what
                // Roslyn's own formatter would produce, purely for observability -> never mutates
                // newContent or affects what gets written below. See
                // docs/reference-code-file-write-paths-v1.md ("Format-and-log diagnostic").
                if (_logger.IsEnabled(LogLevel.Debug) &&
                    string.Equals(Path.GetExtension(filePath), ".cs", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var tree = CSharpSyntaxTree.ParseText(newContent, cancellationToken: cancellationToken);
                        using var formattingWorkspace = new AdhocWorkspace();
                        var formattedRoot = Formatter.Format(await tree.GetRootAsync(cancellationToken), formattingWorkspace, cancellationToken: cancellationToken);
                        var formattedText = formattedRoot.ToFullString();
                        if (formattedText != newContent)
                        {
                            var lineDelta = CountLines(formattedText) - CountLines(newContent);
                            _logger.LogDebug("Formatter divergence for {FilePathWrapper}: written content differs from Formatter.Format output (line delta {LineDelta}).", filePath, lineDelta);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Diagnostic-only -> a parse/format failure here must never block the real write.
                    }
                }

                // The EOL pre-pass above already computed the bytes to write for this file.
                var contentToWrite = contentsToWrite[filePath];
                // What a disk read of the written bytes returns: File.ReadAllText drops the BOM, so a verbatim text that starts
                // with U+FEFF is compared against (watcher), hashed and recorded without it. Identical to contentToWrite otherwise.
                var contentAsRead = WorkspaceFileContent.DiskReadView(contentToWrite, verbatim);

                // Mark as internal change before writing to avoid FileSystemWatcher loop.
                // Content is recorded alongside the timestamp so the watcher handler can verify
                // an incoming event actually matches what we wrote, rather than suppressing by
                // path+timing alone (see AcceptWatcherEvent). Use the EOL-normalized content
                // so the watcher sees what we actually wrote to disk.
                _fileBaseline.ExpectWrite(filePath, contentAsRead);

                for (int attempt = 0; attempt <= retryCount; attempt++)
                {
                    try
                    {
                        // FileIoHelper holds the per-path lock for the duration of the write, so
                        // AcceptWatcherEvent can check FilePathLock.IsLocked and skip its
                        // verification read instead of racing the open handle (see the
                        // Changed-event branch above).
                        // Determine the encoding to use: if the file originally had a UTF-8 BOM, preserve it.
                        System.Text.Encoding? encoding = null;
                        // verbatim writes with no BOM encoder: a leading U+FEFF in the text is itself the BOM and must be emitted once, not twice, and the
                        // file's previous BOM state must not add or drop one.
                        if (!verbatim && _fileBaseline.TryGetBom(filePath, out var hadBom) && hadBom)
                        {
                            encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
                        }
                        await FileIoHelper.WriteAllTextAsync(filePath, contentToWrite, encoding, cancellationToken);
                        success = true;
                        succeeded.Add(filePath);
                        postImages[filePath] = contentAsRead;
                        if (missingBeforeWrite.Contains(filePath))
                        {
                            createdFiles.Add(filePath);
                        }
                        // Update the hash baseline with what we just wrote -> no extra I/O, contentToWrite
                        // is already in memory. See _fileBaseline's declaration-site comment.
                        _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(contentAsRead));
                        // Hash of contentToWrite (the EOL-normalized text that reached disk), not newContent.
                        _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(contentAsRead));
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Wrote changes to {FilePathWrapper} (Attempt {Attempt})", filePath, attempt + 1);
                        }
                        break;
                    }
                    catch (IOException ex)
                    {
                        lastError = WorkspaceReloadCause.Sanitize(ex.Message);
                        if (_logger.IsEnabled(LogLevel.Warning))
                        {
                            _logger.LogWarning("IO error writing to {FilePathWrapper}: {Message}. Retrying... ({Attempt}/{Max})", filePath, ex.Message, attempt + 1, retryCount);
                        }
                        if (attempt < retryCount)
                        {
                            await Task.Delay(500, CancellationToken.None);
                        }
                    }
                    // TODO: cancellation: rethrowing mid-loop would skip rollbackOnPartialFailure and workspace sync and leave written files on disk; decide cancel-vs-rollback semantics; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
                    catch (Exception ex)
                    {
                        lastError = WorkspaceReloadCause.Sanitize(ex.Message);
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Permanent failure writing to {FilePathWrapper}", filePath);
                        }
                        break;
                    }
                }

                if (!success)
                {
                    failed[filePath] = lastError;
                    _failedChangesCache[filePath] = newContent; // Cache for efficient retry
                }
            }

            // ── Rollback on partial failure ─────────────────────────────────────
            // A multi-file change (e.g. a rename touching 5 files) is not atomic across the
            // per-file write loop above. If some files failed after others already succeeded,
            // restore the succeeded files to their pre-images so the change doesn't land
            // half-applied. Best-effort: a rollback write failure is logged, not thrown -> the
            // caller already sees IsError=true and can inspect Summary/FailedFiles.
            var rolledBack = new List<string>();
            var rollbackFailed = new List<string>();
            if (rollbackOnPartialFailure && failed.Count > 0 && succeeded.Count > 0)
            {
                foreach (var filePath in succeeded)
                {
                    try
                    {
                        preImages.TryGetValue(filePath, out var original);
                        _fileBaseline.ExpectWrite(filePath, original ?? "");
                        if (original is null)
                        {
                            await FileIoHelper.DeleteAsync(filePath, CancellationToken.None);
                            _fileBaseline.RemoveHash(filePath);
                            _observedLedger.RemoveObservedForAllAgents(filePath);
                        }
                        else
                        {
                            await FileIoHelper.WriteAllTextAsync(filePath, original, _fileBaseline.TryGetBom(filePath, out var hadBomOnRestore) && hadBomOnRestore ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : null, CancellationToken.None);
                            _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(original));
                            _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(original));
                        }
                        rolledBack.Add(filePath);
                    }
                    catch (Exception ex)
                    {
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Rollback failed for {FilePathWrapper} after partial-apply failure - file may be left in a partially-applied state.", filePath);
                        }
                        if (!noOp.Contains(filePath))
                        {
                            rollbackFailed.Add(filePath);
                        }
                    }
                }
                // A rolled-back edit must not be retried from the cache, whether or not its restore succeeded.
                foreach (var key in failed.Keys)
                {
                    _failedChangesCache.TryRemove(key, out _);
                }
                succeeded.Clear();
                postImages.Clear();
                createdFiles.Clear();
            }

            // Ledger creation happens here, after the rollback decision, not in the write loop above:
            // a rolled-back batch has cleared succeeded and so creates nothing. The in-loop refresh
            // stays update-only. No-op writes (noOp) changed nothing, so they are skipped.
            foreach (var change in changes)
            {
                var filePath = change.Key;
                if (!succeeded.Contains(filePath) || noOp.Contains(filePath))
                {
                    continue;
                }
                _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(WorkspaceFileContent.DiskReadView(contentsToWrite[filePath], verbatim)), createIfMissing: true);
            }

            if (succeeded.Count > 0)
            {
                OperationContext.Current?.MarkWritten(DateTime.UtcNow);
            }

            RecordEditAttributions(scope, succeeded, noOp, deletePaths, preImages);
            CommitEditEffects(scope, succeeded, noOp, failed.Count == 0);

            // --- Proactive Workspace Sync ---
            bool workspaceInSync = false;
            if (succeeded.Count > 0)
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Synchronizing workspace with disk changes...");
                }
                try
                {
                    needsFullReload = await (_postWriteFoldOverride() ?? _folder.ApplyInMemoryDocumentUpdatesAsync)(scope, succeeded, CancellationToken.None);
                    // A changed file the fold could not read leaves the workspace behind disk, so it is not in sync either.
                    workspaceInSync = !needsFullReload && !_loadTracker.HasUnfoldedFiles;
                    if (!needsFullReload)
                    {
                        _kernel.BumpVersion(scope);
                    }
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        // hint-ok: log message for operators; never returned to an agent
                        _logger.LogWarning(ex, "Workspace refresh failed after applying changes. Workspace may be stale; call LoadSolution with forceReload: true to resync.");
                    }
                    _loadTracker.RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteSync, null, ex, oldWorkspaceKept: true);
                    foldFailed = true;
                }
            }

            var summary = ApplyChangesResult.BuildSummary(
                succeeded.Count, deletePaths.Count, failed.Count, rolledBack.Count,
                failed.Keys.Select(f => Path.GetFileName(f)), noOp.Select(f => Path.GetFileName(f)).ToList());

            // Merge EOL findings with the unobserved-target finding; the list stays empty (null on the result) when neither applies.
            var resultFindings = new List<OtherDataItem>(eolFindings);
            resultFindings.AddRange(foldFindings);
            if (unobservedTargets.Count > 0)
            {
                resultFindings.Add(BuildUnobservedTargetFinding(unobservedTargets));
            }

            // Written (not deleted) .cs files that no project contains had no compile check, whatever validateChanges was.
            if (_kernel.Solution is { } writtenSolution)
            {
                var writtenPaths = succeeded.Select(p => (FilePathWrapper)p).Where(changes.ContainsKey);
                resultFindings.AddRange(ValidationEngine.BuildUncheckedFindings(writtenSolution, writtenPaths));
            }

            return new ApplyChangesResult(!(failed.Count == 0), succeeded, failed, summary,
                workspaceInSync, _kernel.Version, preImages, validationReport,
                rolledBack.Count > 0 ? rolledBack : null,
                noOp.Count > 0 ? noOp : null,
                RollbackFailedFiles: rollbackFailed.Count > 0 ? rollbackFailed : null,
                OtherData: resultFindings is { Count: > 0 } ? resultFindings : null,
                NeedsFullReload: needsFullReload,
                PostImages: postImages,
                CreatedFiles: createdFiles);
        }
        finally
        {
            // Disposing the scope releases the OS write lock, runs the hook, then releases the semaphore, which is
            // released even if disposing the OS lock stream or the hook throws. Explicit (not await using): the
            // background reloads below must start only after the release.
            scope.AfterLeaseDisposeForTest = _afterWriteLeaseDispose();
            await scope.DisposeAsync();

            // The post-write background reloads (fold-failure one-shot and the full reload) start only after the release above.
            _coordinator.RunPostWriteReloads(foldFailed, needsFullReload);
        }
    }
}
