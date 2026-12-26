using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.Extensions.Logging;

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
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>One write call to the chokepoint: the changes and the options the PWM forwarder collected.</summary>
internal sealed record WriteRequest(
    Dictionary<FilePathWrapper, string> Changes,
    int RetryCount,
    bool ValidateChanges,
    bool RollbackOnPartialFailure,
    IReadOnlyCollection<FilePathWrapper> DeletePaths,
    bool ExactRestore,
    string? OperationLabel,
    StaleReadPolicy StaleReadPolicy,
    bool Verbatim,
    bool ReportCompileErrors = false,
    IReadOnlyDictionary<FilePathWrapper, FailedWrite>? RetryOf = null);

/// <summary>
/// The retry cache entry of one failed write. <paramref name="Content"/> is the text the call tried to write,
/// <paramref name="PreImage"/> the file before that call (null = did not exist),
/// <paramref name="Leftover"/> the half-written text the failure left on disk, null when it left none.
/// </summary>
internal sealed record FailedWrite(string Content, string? PreImage, string? Leftover);

/// <summary>Per-call mutable working state of one chokepoint write (never returned or serialized).</summary>
internal sealed class WriteAttempt(WriteRequest request)
{
    internal WriteRequest Request { get; } = request;

    internal DiagnosticReport? ValidationReport { get; set; }

    // Errors a report-mode write (ReportCompileErrors) leaves behind; kept apart so no refusal carries them.
    internal DiagnosticReport? LeftErrorsReport { get; set; }

    internal List<FilePathWrapper> UnobservedTargets { get; } = [];

    internal List<OtherDataItem> FoldFindings { get; } = [];

    internal IReadOnlyList<OtherDataItem> EolFindings { get; set; } = [];

    // Keys whose pre-image read returned null, i.e. the file did not exist (an unreadable file refuses the write instead).
    internal HashSet<string> MissingBeforeWrite { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal bool NeedsFullReload { get; set; }

    internal bool FoldFailed { get; set; }

    internal bool WorkspaceInSync { get; set; }

    // The label of a failure's message; differs from Request.OperationLabel only for a retry.
    internal string? MessageLabel { get; init; }

    // Set when the write waited for another flow's edge-gate lease; reported as a finding, on success and on failure.
    internal EdgeGateWaitResult? LeaseWait { get; init; }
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
/// <c>ApplyCoreAsync</c> and never thrown past it; deliberately not a <c>SentinelException</c>. The guard catch blocks that
/// turn a failed check into a refusal let it through by type, so a guard must throw this and never an
/// <see cref="IWriteFailure"/> exception.
/// </summary>
internal sealed class WriteRefusedException(WriteFailure failure) : Exception("The write chokepoint refused the change; the refusal is in Failure.")
{
    internal WriteFailure Failure { get; } = failure;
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

    private readonly ConcurrentDictionary<FilePathWrapper, FailedWrite> _failedChangesCache = new();

    // Upper bound of a caller's retryCount; each retry waits 500 ms per file.
    private const int MaxWriteRetries = 10;

    /// <summary>
    /// Builds the failure of a chokepoint refusal: nothing written. The extras default to the values the early refusals used.
    /// A failing <paramref name="validationResult"/> with no <paramref name="code"/> is a compile rejection; any other report is
    /// the refusal's own.
    /// </summary>
    private static WriteFailure Refuse(
        string? code,
        string summary,
        Dictionary<FilePathWrapper, string> failedFiles,
        bool workspaceInSync = false,
        int workspaceVersion = 0,
        IReadOnlyDictionary<string, string?>? preImages = null,
        DiagnosticReport? validationResult = null,
        IReadOnlyList<IEngineHint>? facts = null)
    {
        var isCompileRejection = code is null && validationResult is { IsError: true };
        return new(
            summary,
            failedFiles,
            RefusalCode: code,
            SucceededFiles: [],
            Diagnostics: isCompileRejection ? validationResult : null,
            PreImages: preImages,
            WorkspaceInSync: workspaceInSync,
            WorkspaceVersion: workspaceVersion,
            RefusalReport: isCompileRejection ? null : validationResult)
        {
            Facts = facts ?? []
        };
    }

    // The exception every failed write of the chokepoint ends with. Never call it from inside a guard's try: the catch-all
    // there would report it as a failure of the guard itself.
    private SentinelException Failed(WriteAttempt attempt, WriteFailure failure)
    {
        if (attempt.LeaseWait is { } wait)
        {
            failure = failure with { OtherData = [.. failure.OtherData ?? [], wait.ToFinding()] };
        }

        return WriteFailureExceptions.Create(failure, attempt.MessageLabel, _editAttribution.EditAttributions);
    }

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
    /// Its re-read fact names a target the call did not delete; a delete-only list carries none.
    /// </summary>
    private static OtherDataItem BuildUnobservedTargetFinding(IReadOnlyList<FilePathWrapper> targets, IReadOnlyCollection<FilePathWrapper> deletePaths)
    {
        var message = $"{targets.Count} target file(s) were changed without this agent having read them first, so staleness could not be checked: {string.Join(", ", targets.Select(t => Path.GetFileName((string)t)))}.";
        var readable = targets.Where(t => !deletePaths.Contains(t)).ToList();
        return new OtherDataItem("WriteChokepoint", message, FindingSeverity.Info) { Fact = readable.Count > 0 ? new ReadTargetHint((string)readable[0]) : null };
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
    /// Refuses a batch (throws <see cref="WriteRefusedException"/>) when a different agent wrote one of its targets after the current call started (see
    /// <see cref="EditAttributionLedger"/>). Returns normally when the write may proceed. A check that itself throws also refuses
    /// (<see cref="FailureCode.WriteGuardFailed"/>); cancellation propagates.
    /// </summary>
    private void RefuseIfConcurrentEdit(WorkspaceWriteScope scope, WriteAttempt attempt)
    {
        var targets = attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths).Select(p => (string)p);
        var exactRestore = attempt.Request.ExactRestore;
        try
        {
            // Undo restores a pre-image rather than a new agent edit; a later step handles it.
            if (exactRestore)
            {
                return;
            }

            var ctx = OperationContext.Current;
            if (ctx is null || ctx.AgentId is null)
            {
                return;
            }

            var conflicts = new Dictionary<FilePathWrapper, string>();
            var writerFacts = new List<IEngineHint>();
            string? firstPath = null;
            foreach (var foreign in _editAttribution.FindForeignWritesSince(targets, ctx.AgentId, ctx.StartSeq))
            {
                var writer = "Written by " + DescribeWriter(foreign.Writer);
                conflicts[(FilePathWrapper)foreign.Path] = writer;
                writerFacts.Add(OtherAgentHint.FromWrite(foreign.Writer, foreign.Path));
                firstPath ??= foreign.Path;
            }

            if (conflicts.Count == 0 || firstPath is null)
            {
                return;
            }

            var writers = string.Join("; ", conflicts.Values);
            throw new WriteRefusedException(Refuse(
                FailureCode.ConcurrentEditRefused,
                $"Refused - {conflicts.Count} target file(s) were changed by another agent after this call started; nothing was written. " +
                $"{writers}. Next: re-read the changed file(s), check that your change still applies, then retry.",
                conflicts,
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                facts: [.. RereadFacts(conflicts.Keys), .. writerFacts.Take(MaxRereadFacts)]));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not WriteRefusedException)
        {
            throw RefuseForGuardFailure(
                attempt,
                "concurrent edit check",
                ex,
                "It could not be verified that no other agent changed the target file(s) during this call. " +
                "This is a server-side failure, not a fault in the submitted change; the check reads the server's in-memory edit attribution ledger, " +
                "so a repeat of this call can fail the same way while that server process is running.");
        }
    }

    /// <summary>
    /// A call's compile gate ran against the solution as it stood then. When a different known agent has written since the call
    /// started, this re-runs the gate against the current solution. It runs inside the lock, so the compile holds up other writers, and
    /// only when such a write exists. Throws <see cref="WriteRefusedException"/> to refuse; returns normally when the write may proceed.
    /// A check that itself throws also refuses (<see cref="FailureCode.WriteGuardFailed"/>); cancellation propagates.
    /// </summary>
    private async Task RefuseIfForeignWriteBreaksBuildAsync(WorkspaceWriteScope scope, WriteAttempt attempt, CancellationToken cancellationToken)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        var exactRestore = attempt.Request.ExactRestore;
        EditAttribution? writer = null;
        try
        {
            var ctx = OperationContext.Current;
            if (exactRestore || ctx is not { AgentId: { } agentId, GatePassed: true } || _kernel.Solution is null)
            {
                return;
            }

            writer = _editAttribution.EditAttributions.LatestForeignSince(ctx.StartSeq, agentId);
            if (writer is null)
            {
                return;
            }

            var report = await ValidationEngine.ValidateChangesAsync(_kernel.Solution, changes, (ctx.GateRemovePaths ?? []).Concat(deletePaths).ToList(), cancellationToken);
            if (!report.IsError || report.Diagnostics.Count == 0)
            {
                return;
            }

            var first = report.Diagnostics[0];
            var why = $"{DescribeWriter(writer)} wrote while this call was running";
            throw new WriteRefusedException(Refuse(
                FailureCode.ConcurrentEditRefused,
                $"Refused - this change passed its compile check, but {why}, and it now introduces {report.Diagnostics.Count} new compiler error(s); nothing was written. " +
                $"First: {first.Id} in {Path.GetFileName((string)first.FilePath)}:{first.StartLine}: {first.Message} " +
                "Next: re-read the files involved, update your change, then retry.",
                changes.Keys.ToDictionary(path => path, _ => why),
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                validationResult: report,
                facts: [.. RereadFacts(changes.Keys), OtherAgentHint.FromWrite(writer, path: null)]));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not WriteRefusedException)
        {
            // With the writer known, the failure came after the lookup: a new call starts after that write and skips this re-check.
            throw RefuseForGuardFailure(
                attempt,
                "re-validation after another agent's write",
                ex,
                writer is null
                    ? "It could not be determined whether another agent wrote during this call. " +
                      "This is a server-side failure, not a fault in the submitted change; the check reads the server's in-memory edit attribution ledger, " +
                      "so a repeat of this call can fail the same way while that server process is running."
                    : "It could not be verified that the change still compiles after the other agent's write. " +
                      "A repeat of this call starts after that write and runs this re-check only if another agent writes again; the ordinary compile check applies to it.");
        }
    }

    /// <summary>
    /// The refusal of a guard that threw: the write is not let through unchecked. Logs the exception and returns the
    /// <see cref="WriteRefusedException"/> for the caller to throw.
    /// </summary>
    private WriteRefusedException RefuseForGuardFailure(WriteAttempt attempt, string guardName, Exception ex, string consequence)
    {
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            _logger.LogWarning(ex, "The {Guard} failed; the write is refused.", guardName);
        }

        var cause = $"the {guardName} failed with {ex.GetType().Name}: {ex.Message.TrimEnd('.')}";
        return new WriteRefusedException(Refuse(
            FailureCode.WriteGuardFailed,
            $"Refused - {cause}. Nothing was written. {consequence}",
            attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths).Distinct().ToDictionary(path => path, _ => cause),
            workspaceInSync: true,
            workspaceVersion: _kernel.Version));
    }

    // Fold-pending guard (non-latching). Runs only under the held workspace write lock. A target whose in-memory text differs from its
    // disk pre-image (beyond the BOM/EOL/trailing-whitespace trivia FoldComparison converges) is folded once from disk and
    // refused with FoldPending; a path already refused since its last fold proceeds with a Warning finding instead.
    // No-op rule: a target whose proposed content equals its disk pre-image (ordinal) is folded inline and never refused.
    // Fills attempt.FoldFindings. exactRestore (UndoChange) is exempt.
    private async Task RefuseIfFoldPendingAsync(WorkspaceWriteScope scope, WriteAttempt attempt, Dictionary<string, string?> preImages, CancellationToken cancellationToken)
    {
        if (attempt.Request.ExactRestore)
        {
            return;
        }

        var targets = attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths);
        var proposed = attempt.Request.Changes;
        var validationReport = attempt.ValidationReport;
        var foldFindings = attempt.FoldFindings;
        var refuse = new List<FilePathWrapper>();
        var foldInline = new List<FilePathWrapper>();
        foreach (var target in targets.Distinct())
        {
            var solution = _kernel.Solution;
            var tracked = solution is null ? null : LinkedDocuments.FindTextDocument(solution, target);
            if (tracked is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await tracked.GetTextAsync(cancellationToken)).ToString();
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
                        foldFindings.Add(new OtherDataItem("WriteChokepoint", $"{fileName} still differs from disk after a fold; the write proceeded against the in-memory text.", FindingSeverity.Warning)
                        {
                            Fact = new WorkspaceReloadHint(_kernel.SolutionFilePath())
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
            return;
        }

        // Fold the no-op and refused files from disk now (the lock is already held) so the retry sees the fresh text.
        await _folder.ApplyInMemoryDocumentUpdatesAsync(scope, refuse.Concat(foldInline).Select(p => (string)p).ToList(), CancellationToken.None);
        _kernel.BumpVersion(scope);
        if (refuse.Count == 0)
        {
            return;
        }

        // Re-compare after the fold. Marking must follow the fold, because WorkspaceLoadTracker.NoteFileFolded clears the marker.
        var refused = new Dictionary<FilePathWrapper, string>();
        foreach (var target in refuse)
        {
            refused[target] = WriteRefusalText.FoldPendingReason;
            var solution = _kernel.Solution;
            var tracked = solution is null ? null : LinkedDocuments.FindTextDocument(solution, target);
            if (tracked is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await tracked.GetTextAsync(cancellationToken)).ToString();
            if (FoldComparison.Compare(diskText, memoryText) == FoldComparisonOutcome.Mismatch)
            {
                _loadTracker.MarkFoldRefused(target);
            }
        }

        throw new WriteRefusedException(Refuse(
            FailureCode.FoldPending,
            $"{FailureCode.FoldPending}: {refused.Count} target file(s) are changing on disk; nothing was written. Next: retry the same call in a moment.",
            refused,
            workspaceInSync: true,
            workspaceVersion: _kernel.Version,
            preImages: preImages,
            validationResult: validationReport));
    }

    /// <summary>
    /// Applies one write. A returned result means the whole request landed; a refused, compile-rejected or failed write throws
    /// an <see cref="IWriteFailure"/> exception. <paramref name="messageLabel"/> labels that message in place of the request's
    /// operation label.
    /// </summary>
    internal async Task<ApplyChangesResult> ApplyAsync(WriteRequest request, CancellationToken cancellationToken, string? messageLabel = null)
    {
        try
        {
            // Waits (bounded by Lease.MaxWait) only while ANOTHER flow holds the edge-gate lease; a no-op otherwise. Holds no workspace lock.
            var leaseWait = await _loadTracker.Lease.WaitForOtherHolderAsync(cancellationToken);
            var attempt = new WriteAttempt(request) { MessageLabel = messageLabel ?? request.OperationLabel, LeaseWait = leaseWait };
            var applied = await ApplyCoreAsync(attempt, cancellationToken);
            return leaseWait is { } waitResult ? waitResult.AppendFindingTo(applied) : applied;
        }
        finally
        {
            // The core commits the call's pending edit effects (RecordWrite) only when a write stands. Anything still pending here
            // belongs to a refused, failed, rolled-back, partially failed or no-op apply (or one that threw), so it is dropped, never
            // left for a later apply in the same call to commit.
            OperationContext.Current?.TakePendingEffects();
        }
    }

    /// <summary>
    /// Re-writes files that failed in previous attempts using cached content. Refuses the whole batch when a file no longer holds what
    /// the failed call left there (<see cref="RefuseIfChangedSinceFailedWrite"/>). The result's <see cref="ApplyChangesResult.PreImages"/>
    /// and <see cref="ApplyChangesResult.CreatedFiles"/> describe the files before the failed call, so an undo record restores that state.
    /// </summary>
    internal async Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles, int retryCount, string? operationLabel, CancellationToken cancellationToken)
    {
        var retryOf = new Dictionary<FilePathWrapper, FailedWrite>();

        if (specificFiles == null || specificFiles.Count == 0)
        {
            foreach (var kvp in _failedChangesCache)
            {
                retryOf[kvp.Key] = kvp.Value;
            }
        }
        else
        {
            foreach (var file in specificFiles)
            {
                if (_failedChangesCache.TryGetValue(file, out var failedWrite))
                {
                    retryOf[file] = failedWrite;
                }
            }
        }

        if (retryOf.Count == 0)
        {
            throw WriteFailureExceptions.Create(
                new WriteFailure("No matching failed changes found in cache to retry. Nothing was written.", [], RefusalCode: FailureCode.NotFound, SucceededFiles: []),
                operationLabel,
                _editAttribution.EditAttributions);
        }

        var toRetry = new DocumentChangeSet();
        foreach (var kvp in retryOf)
        {
            toRetry[kvp.Key] = kvp.Value.Content;
        }

        ApplyChangesResult result;
        try
        {
            // Report mode, not a refusal: other files may have changed since the failure, so the errors this retry introduces are returned.
            result = await ApplyAsync(new WriteRequest(toRetry, retryCount, false, false, [], false, null, StaleReadPolicy.None, false, ReportCompileErrors: true, RetryOf: retryOf), cancellationToken, operationLabel);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WriteRejectedException)
        {
            // Nothing was written, but ApplyAsync may already have cleared these entries. A newer failure's entry wins (TryAdd).
            foreach (var kvp in retryOf)
            {
                _failedChangesCache.TryAdd(kvp.Key, kvp.Value);
            }

            throw;
        }

        var preImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var created = new List<string>();
        foreach (var file in result.SucceededFiles)
        {
            var before = retryOf[file].PreImage;
            preImages[file] = before;
            if (before is null)
            {
                created.Add(file);
            }
        }

        return result with { PreImages = preImages, CreatedFiles = created };
    }

    // A retry writes content built against the file as it was before the failed call. It may only replace that same text, or the
    // half-written text the failed call itself left. One changed file refuses the whole batch.
    private void RefuseIfChangedSinceFailedWrite(WriteAttempt attempt, Dictionary<string, string?> preImages)
    {
        if (attempt.Request.RetryOf is not { } retryOf)
        {
            return;
        }

        var refused = new Dictionary<FilePathWrapper, string>();
        var reread = new List<FilePathWrapper>();
        var unchanged = new List<string>();
        foreach (var (file, failedWrite) in retryOf)
        {
            preImages.TryGetValue(file, out var current);
            if (ChangedSinceFailedWriteReason(failedWrite, current) is not { } reason)
            {
                unchanged.Add((string)file);
                continue;
            }

            refused[file] = reason;
            if (current is not null)
            {
                reread.Add(file);
            }
        }

        if (refused.Count == 0)
        {
            return;
        }

        var details = string.Join("; ", refused.Select(r => $"{Path.GetFileName((string)r.Key)}: {r.Value}"));
        throw new WriteRefusedException(Refuse(
            FailureCode.StaleRead,
            $"{FailureCode.StaleRead}: {refused.Count} of {retryOf.Count} file(s) of this retry cannot be written safely; nothing was written and the cached content is kept. {details}",
            refused,
            workspaceInSync: true,
            workspaceVersion: _kernel.Version,
            preImages: preImages,
            facts: [.. RereadFacts(reread), .. RetrySubsetFacts(unchanged)]));
    }

    // Why the file no longer holds what the failed write left there, or null when a retry may replace it.
    private static string? ChangedSinceFailedWriteReason(FailedWrite failedWrite, string? current)
    {
        if (current == failedWrite.PreImage || (failedWrite.Leftover is not null && current == failedWrite.Leftover))
        {
            return null;
        }

        return current is null ? "Deleted after the failed write." : "Changed after the failed write.";
    }

    // The one-call retry of a refused retry: the cached files that are still safe to write.
    private static IReadOnlyList<IEngineHint> RetrySubsetFacts(IReadOnlyCollection<string> safeFiles)
        => safeFiles.Count > 0
            ? [new RetryInputsHint(new Dictionary<string, string> { ["specificFiles"] = JsonSerializer.Serialize(safeFiles) }, [])]
            : [];

    // Always throws. For a retry the refusal also offers the files that were read and still match the failed call.
    private void RefuseUnreadableTargets(WriteAttempt attempt, Dictionary<string, string?> preImages, Dictionary<FilePathWrapper, string> unreadable)
    {
        List<string> safe = [];
        if (attempt.Request.RetryOf is { } retryOf)
        {
            foreach (var (file, failedWrite) in retryOf)
            {
                if (preImages.TryGetValue(file, out var current) && ChangedSinceFailedWriteReason(failedWrite, current) is null)
                {
                    safe.Add((string)file);
                }
            }
        }

        var details = string.Join("; ", unreadable.Select(u => $"{(string)u.Key}: {u.Value}"));
        throw new WriteRefusedException(Refuse(
            FailureCode.WriteGuardFailed,
            $"Refused - {unreadable.Count} target file(s) cannot be read, so they cannot be checked or restored. Nothing was written. {details} " +
            "The same call can succeed once each listed file can be opened for reading.",
            unreadable,
            workspaceInSync: true,
            workspaceVersion: _kernel.Version,
            preImages: preImages,
            facts: RetrySubsetFacts(safe)));
    }

    // Called right after a write failed for good. Keeps the state a later retry is compared against.
    private async Task<FailedWrite> CaptureFailedWriteAsync(WriteAttempt attempt, string filePath, string content, string? preImage, string contentAsRead)
    {
        // A failed retry keeps the baseline of the first failure: its own pre-image may already be half-written.
        FailedWrite? earlier = null;
        attempt.Request.RetryOf?.TryGetValue(filePath, out earlier);
        var original = earlier is null ? preImage : earlier.PreImage;

        string? leftover = null;
        try
        {
            var after = await _kernel.FileSystem.ReadAllTextIfExistsAsync(filePath, CancellationToken.None);
            // Only a partial copy of what was being written counts as ours; any other difference is somebody else's change.
            if (after is not null && after != original && (after == earlier?.Leftover || contentAsRead.StartsWith(after, StringComparison.Ordinal)))
            {
                leftover = after;
            }
        }
        catch (Exception ex)
        {
            // Unreadable right after the failure: a retry then only accepts the original text.
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning("Could not read {FilePathWrapper} after its failed write: {Message}", filePath, ex.Message);
            }
        }

        return new FailedWrite(content, original, leftover);
    }

    // Unrecoverable blob-integrity halt (see IUnrecoverableBreaker), checked first. It has no reset. Enforced here, at the
    // write chokepoint every .cs mutation routes through, rather than from a list of mutating
    // tool names in the request filter: a name list would silently omit any tool added later,
    // which is the same forget-a-call-site mode this whole change exists to close. Read-only
    // tools never reach this method, so they stay available with nothing to maintain.
    // The request filter adds a matching IsError at the protocol level; this is the guarantee.
    private void ThrowIfHalted()
    {
        string? unrecoverableHalt = _unrecoverableBreaker.StateMessage();
        if (unrecoverableHalt is not null)
        {
            throw new SessionHaltedException(unrecoverableHalt) { Facts = _unrecoverableBreaker.Facts };
        }
    }

    // A failed reload leaves the loaded solution possibly out of sync with disk, so refuse source
    // edits until a reload succeeds. Structural targets stay allowed so the file that broke the
    // reload can be repaired. exactRestore (undo) is refused too.
    // See docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md slice 3.
    private void RefuseIfWorkspaceStale(WriteAttempt attempt)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        var reloadFailure = _loadTracker.ReloadFailure;
        if (reloadFailure is not null)
        {
            var staleBlocked = changes.Keys.Concat(deletePaths)
                .Where(target => !WorkspaceStaleText.IsStructuralTarget(target))
                .ToList();
            if (staleBlocked.Count > 0)
            {
                throw new WriteRefusedException(Refuse(
                    FailureCode.WorkspaceStale,
                    $"Refused - the workspace is stale. {WorkspaceStaleText.Reason(reloadFailure)} {WorkspaceStaleText.Recovery}",
                    staleBlocked.ToDictionary(f => f, _ => "Workspace is stale after a failed reload."),
                    facts: [new WorkspaceReloadHint(_kernel.SolutionFilePath())]));
            }
        }
    }

    // Single-agent opener check: only the agent that opened the open ledger may write (see OpenerTrackingLedger.OpenerConflict).
    private void RefuseIfOpenerConflict(WriteAttempt attempt)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        var exactRestore = attempt.Request.ExactRestore;
        if (!exactRestore && _ledger.OpenerConflict() is { } opener)
        {
            var openerType = string.IsNullOrEmpty(opener.AgentType) ? string.Empty : $" ({opener.AgentType})";
            var openerConflict = $"The scoped operation ledger for '{_ledger.OpenOperationName}' was opened by agent '{opener.AgentId}'{openerType} via {opener.Tool ?? "an unknown tool"}; only that agent may write until it resolves the unresolved call sites.";
            throw new WriteRefusedException(Refuse(
                FailureCode.ScopedLedgerOwnedByOtherAgent,
                $"Refused - {openerConflict} Nothing was written. Option: retry this call after that agent has resolved them.",
                changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => openerConflict),
                facts: [new LedgerHint(LedgerHintKey.List), opener]));
        }
    }

    // Scoped operation ledger (see docs/current/plans/closed/plan_scoped_operation_ledger.md, Decision 2):
    // while a ledger is open, a target is refused unless it is one of the ledger's own tracked
    // files (IsBlocked deliberately allows those through, since that's exactly where RecordFix's
    // resolving edits must land). Unlike the two halts above, this is scoped to specific files
    // rather than the whole session -> checked per-target, not unconditionally.
    private void RefuseIfLedgerBlocks(WriteAttempt attempt)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        foreach (var target in changes.Keys.Concat(deletePaths))
        {
            if (_ledger.IsBlocked(target, out var ledgerBlockReason))
            {
                throw new WriteRefusedException(Refuse(
                    FailureCode.ScopedLedgerBlocked,
                    $"Refused - '{Path.GetFileName(target)}' has an open scoped operation ledger entry: {ledgerBlockReason}",
                    new Dictionary<FilePathWrapper, string> { [target] = ledgerBlockReason ?? "Blocked by an open scoped operation ledger entry." },
                    facts: [new LedgerHint(LedgerHintKey.List)]));
            }
        }
    }

    private void RefuseIfWriteDeleteOverlap(WriteAttempt attempt)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        if (deletePaths.Count > 0 && changes.Keys.Any(deletePaths.Contains))
        {
            var overlap = changes.Keys.Where(deletePaths.Contains).ToList();
            throw new WriteRefusedException(Refuse(
                FailureCode.InvalidArgument,
                $"Refused - {overlap.Count} path(s) appear in both changes and deletePaths: " +
                $"{string.Join(", ", overlap.Select(f => Path.GetFileName(f)))}.",
                overlap.ToDictionary(f => f, _ => "Path given as both a write and a delete target.")));
        }
    }

    // Pre-lock validation: compiles an in-memory fork without holding the write lock,
    // consistent with the existing external validate-then-apply pattern.
    private async Task RefuseIfCompileFailsAsync(WriteAttempt attempt, CancellationToken cancellationToken)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        var validateChanges = attempt.Request.ValidateChanges;
        if (attempt.Request.ReportCompileErrors && !validateChanges && _kernel.Solution != null)
        {
            // Report mode: the same compile, but the errors are returned with the result instead of refusing. The gate is not marked passed.
            var residue = await ValidationEngine.ValidateChangesAsync(_kernel.Solution, changes, deletePaths.Count > 0 ? deletePaths : null, cancellationToken: cancellationToken);
            if (residue.IsError)
            {
                attempt.LeftErrorsReport = residue;
            }
            else
            {
                attempt.ValidationReport = residue;
            }
        }
        else if (validateChanges && _kernel.Solution != null)
        {
            // deleted files are dropped from the candidate so a delete that breaks other code is refused before any write
            var validationReport = await ValidationEngine.ValidateChangesAsync(_kernel.Solution, changes, deletePaths.Count > 0 ? deletePaths : null, cancellationToken: cancellationToken);
            attempt.ValidationReport = validationReport;
            if (validationReport.IsError)
            {
                throw new WriteRefusedException(Refuse(
                    null,
                    $"Validation failed with {validationReport.Diagnostics.Count} new error(s); no files written.",
                    [],
                    validationResult: validationReport,
                    facts: await StaleTargetRereadFactsAsync(attempt, cancellationToken)));
            }

            OperationContext.Current?.MarkGatePassed();
        }
    }

    // Cross-process write lock (OS level, FileShare.None) so a second server process writing the same
    // solution is refused here instead of racing us. Rules: (a) the workspace write lock is always taken first, then
    // this lock, never the reverse; (b) the FileStream lock is NOT re-entrant, so it is taken only at this
    // entry point - ApplyInMemoryDocumentUpdatesAsync must never take it; (c) it is never held across compile
    // validation (before the workspace write lock) or a full MSBuild reload (the background reload in finally runs
    // after release). Accepted gap: the blob write happens after this method returns, so it is not covered.
    // The lock is held by the scope (released by scope.DisposeAsync in the caller's finally), so nothing is returned.
    private async Task AcquireOsLockOrRefuseAsync(WorkspaceWriteScope scope, WriteAttempt attempt, CancellationToken cancellationToken)
    {
        var changes = attempt.Request.Changes;
        var deletePaths = attempt.Request.DeletePaths;
        var operationLabel = attempt.Request.OperationLabel;
        var lockRoot = _kernel.WriteLockRoot();
        if (lockRoot is null)
        {
            return;
        }

        var lockCtx = OperationContext.Current;
        var lockHolder = new WriteLockHolder(lockCtx?.SessionId, lockCtx?.AgentId, lockCtx?.OperationName ?? operationLabel, lockCtx?.Reason, DateTime.UtcNow);
        var lockAcquired = await scope.AcquireOsLockAsync(lockHolder, _kernel.WriteLockOptions.ChokepointWait, cancellationToken);
        if (!lockAcquired.Acquired)
        {
            var busy = lockAcquired.BusyMessage();
            throw new WriteRefusedException(Refuse(
                FailureCode.WriteLockBusy,
                $"{FailureCode.WriteLockBusy}: {busy}",
                changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => busy),
                facts: lockAcquired.BusyHolder is { } holder
                    ? [new OtherAgentHint(OtherAgentHintKey.WriteLockHolder, holder.AgentId, Tool: holder.ToolName, UtcTime: holder.SinceUtc, Reason: holder.Reason)]
                    : []));
        }
        _afterWriteLockAcquired()?.Invoke();
    }

    // The chokepoint body; see ApplyProposedChangesAsync, the public wrapper, for the contract.
    private async Task<ApplyChangesResult> ApplyCoreAsync(WriteAttempt attempt, CancellationToken cancellationToken)
    {
        var request = attempt.Request;
        try
        {
            // A long single tool call (batch edits) keeps resetting the idle clock at every write.
            ServerActivityTracker.Shared.Touch();

            // ── Pre-lock guards ──────────────────────────────────────────────
            ThrowIfHalted();
            RefuseIfWorkspaceStale(attempt);
            RefuseIfOpenerConflict(attempt);
            RefuseIfLedgerBlocks(attempt);
            RefuseIfWriteDeleteOverlap(attempt);

            // External drift no longer halts the session (replaced by per-file protection): drift on a file the agent
            // read or edited is caught per agent by StaleRead (observed-content ledger), and an in-memory document that
            // differs from disk is caught by FoldPending. the drift list is kept for ExternalFileDrift visibility only.
            await RefuseIfCompileFailsAsync(attempt, cancellationToken);

            var scope = await _kernel.EnterWriteAsync(cancellationToken);

            // Clear retry cache for this specific batch
            foreach (var key in request.Changes.Keys.Concat(request.DeletePaths))
            {
                _failedChangesCache.TryRemove(key, out _);
            }

            try
            {
                if (_kernel.Solution == null)
                {
                    throw new SolutionNotLoadedException("Solution not loaded.");
                }

                // ── Kernel lock guards ───────────────────────────────────────
                // Another agent wrote a target after this call started: refuse the whole batch before any write.
                RefuseIfConcurrentEdit(scope, attempt);

                // Another agent wrote elsewhere while this call ran: the compile gate saw an older solution, so run it again here.
                await RefuseIfForeignWriteBreaksBuildAsync(scope, attempt, cancellationToken);

                await AcquireOsLockOrRefuseAsync(scope, attempt, cancellationToken);

                // ── OS lock: pre-image capture and the guards that need it ───────
                var preImages = await CapturePreImagesAsync(attempt, cancellationToken);
                RefuseIfChangedSinceFailedWrite(attempt, preImages);
                await RefuseIfStaleReadAsync(attempt, preImages, cancellationToken);
                await RefuseIfFoldPendingAsync(scope, attempt, preImages, cancellationToken);
                var contentsToWrite = ComputeContentsToWriteOrRefuse(attempt, preImages);
                RecordBomState(attempt, preImages);

                // ── Write: deletes, writes, rollback ─────────────────────────────
                var write = new DiskWriteResult();
                // Last point where a cancel is honoured. From the first touched file on, the writes, the rollback and the in-memory sync
                // take no token: a cancel there would leave a half-written batch with no undo record.
                cancellationToken.ThrowIfCancellationRequested();
                await ApplyDeletesAsync(attempt, write);
                await WriteFilesAsync(attempt, preImages, contentsToWrite, write);
                await RollbackAsync(attempt, preImages, write);

                // ── Post-write: observed state, attribution, in-memory sync, result ──
                RecordObservedState(attempt, contentsToWrite, write);
                RecordWrite(scope, attempt, preImages, write);
                await SyncInMemoryAsync(scope, attempt, write);
                return BuildResult(attempt, preImages, write);
            }
            finally
            {
                // Disposing the scope releases the OS write lock, runs the hook, then releases the semaphore, which is
                // released even if disposing the OS lock stream or the hook throws. Explicit (not await using): the
                // background reloads below must start only after the release.
                scope.AfterLeaseDisposeForTest = _afterWriteLeaseDispose();
                await scope.DisposeAsync();

                // The post-write background reloads (fold-failure one-shot and the full reload) start only after the release above.
                _coordinator.RunPostWriteReloads(attempt.FoldFailed, attempt.NeedsFullReload);
            }
        }
        catch (WriteRefusedException refused)
        {
            throw Failed(attempt, refused.Failure);
        }
    }

    // OS lock phase. Read every file BEFORE writing. null means the file did not previously
    // exist (undo should delete it rather than restore content).
    // Must run inside the lock and before the first write.
    private async Task<Dictionary<string, string?>> CapturePreImagesAsync(WriteAttempt attempt, CancellationToken cancellationToken)
    {
        var preImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new Dictionary<FilePathWrapper, string>();
        foreach (var key in attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths))
        {
            try
            {
                var preImage = await _kernel.FileSystem.ReadAllTextIfExistsAsync(key, cancellationToken);
                preImages[key] = preImage;
                if (preImage is null && attempt.Request.Changes.ContainsKey(key) && !attempt.Request.DeletePaths.Contains(key))
                {
                    attempt.MissingBeforeWrite.Add(key);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unreadable[key] = $"The file cannot be read ({ex.GetType().Name}: {WorkspaceReloadCause.Sanitize(ex.Message).TrimEnd('.')}).";
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning(ex, "Pre-image capture failed for {FilePathWrapper}; the write is refused.", key);
                }
            }
        }

        if (unreadable.Count > 0)
        {
            RefuseUnreadableTargets(attempt, preImages, unreadable);
        }

        return preImages;
    }

    // Stale-read guard (observed-content ledger): refuse the whole batch, non-latching, when a target this agent has read
    // changed since (in memory or on disk). Targets without a ledger entry are allowed. exactRestore (UndoChange) is exempt.
    // Targets written without a prior read by this agent are collected in attempt.UnobservedTargets (an info finding on success).
    private async Task RefuseIfStaleReadAsync(WriteAttempt attempt, Dictionary<string, string?> preImages, CancellationToken cancellationToken)
    {
        if (attempt.Request.StaleReadPolicy == StaleReadPolicy.None || attempt.Request.ExactRestore)
        {
            return;
        }

        var staleFiles = new Dictionary<FilePathWrapper, string>();
        foreach (var target in attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths))
        {
            if (!_observedLedger.TryGetObservedHash(target, out _))
            {
                // unobserved target: allowed, but reported as a finding when it exists on disk (a new file cannot have been read)
                if (attempt.Request.StaleReadPolicy == StaleReadPolicy.RefuseIfObservedStale && preImages.TryGetValue(target, out var unobservedDiskText) && unobservedDiskText is not null)
                {
                    attempt.UnobservedTargets.Add(target);
                }
                continue;
            }

            preImages.TryGetValue(target, out var diskText);
            if (await StaleReasonAsync(target, diskText, cancellationToken) is { } staleReason)
            {
                staleFiles[target] = staleReason;
            }
        }

        if (staleFiles.Count > 0)
        {
            throw new WriteRefusedException(Refuse(
                FailureCode.StaleRead,
                $"{FailureCode.StaleRead}: {staleFiles.Count} target file(s) changed after you last read them; nothing was written. {WriteRefusalText.StaleReadNext}",
                staleFiles,
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                preImages: preImages,
                validationResult: attempt.ValidationReport,
                facts: RereadFacts(staleFiles.Keys)));
        }
    }

    // Why a target this agent has read counts as stale, or null when it was never read or still matches.
    // diskText null = file missing or unreadable: counts as stale. No in-memory document: disk-only comparison.
    private async Task<string?> StaleReasonAsync(FilePathWrapper target, string? diskText, CancellationToken cancellationToken)
    {
        if (!_observedLedger.TryGetObservedHash(target, out var observedHash))
        {
            return null;
        }

        var diskMatches = diskText is not null && ContentFingerprint.Compute(diskText) == observedHash;
        var tracked = LinkedDocuments.FindTextDocument(_kernel.Solution!, target);
        var memoryMatches = true;
        if (tracked is not null)
        {
            var memoryText = (await tracked.GetTextAsync(cancellationToken)).ToString();
            memoryMatches = ContentFingerprint.Compute(memoryText) == observedHash;
        }

        if (diskMatches && memoryMatches)
        {
            return null;
        }

        return diskMatches ? "changed in the workspace since you last read it" : "changed on disk since you last read it";
    }

    // The compile gate runs before the stale-read guard, so a compile refusal of a stale target carries its re-read fact: the same
    // write repeated without the gate would be refused with StaleRead. Empty when the call has no stale-read policy.
    private async Task<IReadOnlyList<IEngineHint>> StaleTargetRereadFactsAsync(WriteAttempt attempt, CancellationToken cancellationToken)
    {
        if (attempt.Request.StaleReadPolicy == StaleReadPolicy.None || attempt.Request.ExactRestore)
        {
            return [];
        }

        var stale = new List<FilePathWrapper>();
        foreach (var target in attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths))
        {
            if (!_observedLedger.TryGetObservedHash(target, out _))
            {
                continue;
            }

            string? diskText;
            try
            {
                diskText = await _kernel.FileSystem.ReadAllTextIfExistsAsync(target, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                diskText = null;
            }

            if (await StaleReasonAsync(target, diskText, cancellationToken) is not null)
            {
                stale.Add(target);
            }
        }

        return RereadFacts(stale);
    }

    // Resolver-based EOL pre-pass: computes the bytes to write per file and any attribution findings (set on
    // attempt.EolFindings), and refuses (before any delete or write) only on a non-uniform result.
    private Dictionary<string, string> ComputeContentsToWriteOrRefuse(WriteAttempt attempt, Dictionary<string, string?> preImages)
    {
        var prePass = ComputeEolPrePass(attempt.Request.Changes, preImages, attempt.Request.ExactRestore, attempt.Request.OperationLabel, attempt.Request.Verbatim);
        if (prePass.Refusal is not null)
        {
            throw new WriteRefusedException(Refuse(
                FailureCode.EolChangeRefused,
                $"{FailureCode.EolChangeRefused}: {prePass.Refusal}",
                new Dictionary<FilePathWrapper, string> { [(FilePathWrapper)prePass.RefusalFile!] = prePass.Refusal },
                workspaceInSync: true,
                workspaceVersion: _kernel.Version,
                preImages: preImages,
                validationResult: attempt.ValidationReport));
        }

        attempt.EolFindings = prePass.Findings;
        return prePass.ContentsToWrite;
    }

    // BOM state as it is on disk now, read before any delete or write. Only for files the pre-image read found.
    private void RecordBomState(WriteAttempt attempt, Dictionary<string, string?> preImages)
    {
        foreach (var target in attempt.Request.Changes.Keys.Concat(attempt.Request.DeletePaths))
        {
            if (preImages.TryGetValue(target, out var existingText) && existingText is not null)
            {
                _fileBaseline.RecordBom(target, _kernel.FileSystem.HasUtf8Bom(target));
            }
        }
    }

    // Write phase, deletes. Handled as their own pass, before the write loop (WriteFilesAsync), so a delete failure is
    // tracked the same way a write failure is (failed/succeeded/rollback), and so a
    // deleted path ends up in `succeeded` for ApplyInMemoryDocumentUpdatesAsync -> which
    // already removes the tracked Document for any affected file that no longer exists
    // on disk (originally written for the old half of a rename, but generically correct
    // here too).
    private async Task ApplyDeletesAsync(WriteAttempt attempt, DiskWriteResult write)
    {
        foreach (var filePath in attempt.Request.DeletePaths)
        {
            _fileBaseline.ExpectWrite(filePath, string.Empty);
            try
            {
                await _kernel.FileSystem.DeleteAsync(filePath, CancellationToken.None);
                write.Succeeded.Add(filePath);
                _fileBaseline.RemoveHash(filePath);
                _observedLedger.RemoveObservedForAllAgents(filePath);
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Deleted {FilePathWrapper}", filePath);
                }
            }
            catch (Exception ex)
            {
                write.Failed[filePath] = WorkspaceReloadCause.Sanitize(ex.Message);
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    _logger.LogError(ex, "Failed to delete {FilePathWrapper}", filePath);
                }
            }
        }
    }

    // Write phase, the write loop. write.PostImages is the exact text written per file (post EOL pre-pass). No-op writes, deletes and
    // failed writes get no entry; rollback clears it.
    // The retry loop counter is tryNumber (it was `attempt` in the old inline body, which now names the WriteAttempt).
    private async Task WriteFilesAsync(WriteAttempt attempt, Dictionary<string, string?> preImages, Dictionary<string, string> contentsToWrite, DiskWriteResult write)
    {
        // Bounded: the loop holds the write locks and no longer stops on a cancel.
        var retryCount = Math.Clamp(attempt.Request.RetryCount, 0, MaxWriteRetries);
        foreach (var change in attempt.Request.Changes)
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
                write.Succeeded.Add(filePath);
                write.NoOp.Add(filePath);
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
                    var tree = CSharpSyntaxTree.ParseText(newContent);
                    using var formattingWorkspace = new AdhocWorkspace();
                    var formattedRoot = Formatter.Format(await tree.GetRootAsync(), formattingWorkspace);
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
            var contentAsRead = WorkspaceFileContent.DiskReadView(contentToWrite, attempt.Request.Verbatim);

            // Mark as internal change before writing to avoid FileSystemWatcher loop.
            // Content is recorded alongside the timestamp so the watcher handler can verify
            // an incoming event actually matches what we wrote, rather than suppressing by
            // path+timing alone (see AcceptWatcherEvent). Use the EOL-normalized content
            // so the watcher sees what we actually wrote to disk.
            _fileBaseline.ExpectWrite(filePath, contentAsRead);

            for (int tryNumber = 0; tryNumber <= retryCount; tryNumber++)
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
                    if (!attempt.Request.Verbatim && _fileBaseline.TryGetBom(filePath, out var hadBom) && hadBom)
                    {
                        encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
                    }
                    await _kernel.FileSystem.WriteAllTextAsync(filePath, contentToWrite, encoding, CancellationToken.None);
                    success = true;
                    write.Succeeded.Add(filePath);
                    write.PostImages[filePath] = contentAsRead;
                    if (attempt.MissingBeforeWrite.Contains(filePath))
                    {
                        write.CreatedFiles.Add(filePath);
                    }
                    // Update the hash baseline with what we just wrote -> no extra I/O, contentToWrite
                    // is already in memory. See _fileBaseline's declaration-site comment.
                    _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(contentAsRead));
                    // Hash of contentToWrite (the EOL-normalized text that reached disk), not newContent.
                    _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(contentAsRead));
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Wrote changes to {FilePathWrapper} (Attempt {Attempt})", filePath, tryNumber + 1);
                    }
                    break;
                }
                catch (IOException ex)
                {
                    lastError = WorkspaceReloadCause.Sanitize(ex.Message);
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("IO error writing to {FilePathWrapper}: {Message}. Retrying... ({Attempt}/{Max})", filePath, ex.Message, tryNumber + 1, retryCount);
                    }
                    if (tryNumber < retryCount)
                    {
                        await Task.Delay(500, CancellationToken.None);
                    }
                }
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
                write.Failed[filePath] = lastError;
                var failedWrite = await CaptureFailedWriteAsync(attempt, filePath, newContent, preImage, contentAsRead);
                if (failedWrite.Leftover is not null)
                {
                    failedWrite = await RestoreHalfWrittenAsync(filePath, failedWrite, write);
                }
                _failedChangesCache[filePath] = failedWrite; // Cache for efficient retry
            }
        }
    }

    // A failed write that left a partial copy of its text is undone here, with or without a batch rollback: the file is
    // reported as not written, so it has to hold its previous content. If the restore fails too, the file is reported as
    // not restored and SyncInMemoryAsync reads the partial text back.
    private async Task<FailedWrite> RestoreHalfWrittenAsync(string filePath, FailedWrite failedWrite, DiskWriteResult write)
    {
        try
        {
            var original = failedWrite.PreImage;
            _fileBaseline.ExpectWrite(filePath, original ?? "");
            if (original is null)
            {
                await _kernel.FileSystem.DeleteAsync(filePath, CancellationToken.None);
                _fileBaseline.RemoveHash(filePath);
            }
            else
            {
                await _kernel.FileSystem.WriteAllTextAsync(filePath, original, _fileBaseline.TryGetBom(filePath, out var hadBom) && hadBom ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : null, CancellationToken.None);
                _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(original));
            }

            return failedWrite with { Leftover = null };
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "Could not restore {FilePathWrapper} after its failed write left partial content.", filePath);
            }
            write.RollbackFailed.Add(filePath);
            return failedWrite;
        }
    }

    // Rollback on partial failure. A multi-file change (e.g. a rename touching 5 files) is not atomic across the
    // per-file write loop (WriteFilesAsync). If some files failed after others already succeeded,
    // restore the succeeded files to their pre-images so the change doesn't land
    // half-applied. Best-effort: a rollback write failure is logged, not thrown -> the
    // caller gets the write failure BuildResult throws, which names the files not restored.
    private async Task RollbackAsync(WriteAttempt attempt, Dictionary<string, string?> preImages, DiskWriteResult write)
    {
        if (attempt.Request.RollbackOnPartialFailure && write.Failed.Count > 0 && write.Succeeded.Count > 0)
        {
            foreach (var filePath in write.Succeeded)
            {
                try
                {
                    preImages.TryGetValue(filePath, out var original);
                    _fileBaseline.ExpectWrite(filePath, original ?? "");
                    if (original is null)
                    {
                        await _kernel.FileSystem.DeleteAsync(filePath, CancellationToken.None);
                        _fileBaseline.RemoveHash(filePath);
                        _observedLedger.RemoveObservedForAllAgents(filePath);
                    }
                    else
                    {
                        await _kernel.FileSystem.WriteAllTextAsync(filePath, original, _fileBaseline.TryGetBom(filePath, out var hadBomOnRestore) && hadBomOnRestore ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : null, CancellationToken.None);
                        _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(original));
                        _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(original));
                    }
                    write.RolledBack.Add(filePath);
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Rollback failed for {FilePathWrapper} after partial-apply failure - file may be left in a partially-applied state.", filePath);
                    }
                    if (!write.NoOp.Contains(filePath))
                    {
                        write.RollbackFailed.Add(filePath);
                    }
                }
            }
            // A rolled-back edit must not be retried from the cache, whether or not its restore succeeded.
            foreach (var key in write.Failed.Keys)
            {
                _failedChangesCache.TryRemove(key, out _);
            }

            var stillChanged = new HashSet<string>(write.RollbackFailed, StringComparer.OrdinalIgnoreCase);
            write.Succeeded.RemoveAll(path => !stillChanged.Contains(path));
            write.CreatedFiles.RemoveAll(path => !stillChanged.Contains(path));
            foreach (var path in write.PostImages.Keys.Where(path => !stillChanged.Contains(path)).ToList())
            {
                write.PostImages.Remove(path);
            }
        }
    }

    // Post-write phase. Ledger creation happens here, after the rollback decision, not in the write loop:
    // a rolled-back batch has cleared succeeded and so creates nothing. The in-loop refresh
    // stays update-only. No-op writes (noOp) changed nothing, so they are skipped.
    private void RecordObservedState(WriteAttempt attempt, Dictionary<string, string> contentsToWrite, DiskWriteResult write)
    {
        foreach (var change in attempt.Request.Changes)
        {
            var filePath = change.Key;
            if (!write.Succeeded.Contains(filePath) || write.NoOp.Contains(filePath))
            {
                continue;
            }
            _observedLedger.RefreshObservedForWriter(filePath, WorkspaceFileContent.ComputeContentHash(WorkspaceFileContent.DiskReadView(contentsToWrite[filePath], attempt.Request.Verbatim)), createIfMissing: true);
        }

        if (write.Succeeded.Count > 0)
        {
            OperationContext.Current?.MarkWritten(DateTime.UtcNow);
        }
    }

    private void RecordWrite(WorkspaceWriteScope scope, WriteAttempt attempt, Dictionary<string, string?> preImages, DiskWriteResult write)
    {
        try
        {
            _editAttribution.RecordAttributions(
                write,
                attempt.Request.DeletePaths,
                preImages,
                OperationContext.Current,
                path => _fileBaseline.TryGetHash(path, out var hash) ? hash : null);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit attribution recording failed; the write itself succeeded.");
            }
        }

        try
        {
            _editAttribution.CommitEffects(write, OperationContext.Current);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit effect commit failed; the write itself succeeded.");
            }
        }
    }

    // --- Proactive Workspace Sync ---
    private async Task SyncInMemoryAsync(WorkspaceWriteScope scope, WriteAttempt attempt, DiskWriteResult write)
    {
        // A file left half-written is changed on disk too, though it is not in Succeeded.
        var changed = write.Succeeded.Union(write.RollbackFailed, StringComparer.OrdinalIgnoreCase).ToList();
        if (changed.Count > 0)
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Synchronizing workspace with disk changes...");
            }
            try
            {
                attempt.NeedsFullReload = await (_postWriteFoldOverride() ?? _folder.ApplyInMemoryDocumentUpdatesAsync)(scope, changed, CancellationToken.None);
                // A changed file the fold could not read leaves the workspace behind disk, so it is not in sync either.
                attempt.WorkspaceInSync = !attempt.NeedsFullReload && !_loadTracker.HasUnfoldedFiles;
                if (!attempt.NeedsFullReload)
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
                attempt.FoldFailed = true;
            }
        }
    }

    private ApplyChangesResult BuildResult(WriteAttempt attempt, Dictionary<string, string?> preImages, DiskWriteResult write)
    {
        var summary = ApplyChangesResult.BuildSummary(
            write.Succeeded.Count, attempt.Request.DeletePaths.Count, write.Failed.Count, write.RolledBack.Count,
            write.Failed.Keys.Select(f => Path.GetFileName(f)), write.NoOp.Select(f => Path.GetFileName(f)).ToList(), write.RollbackFailed.Count);

        // Merge EOL findings with the unobserved-target finding; the list stays empty (null on the result) when neither applies.
        var resultFindings = new List<OtherDataItem>(attempt.EolFindings);
        resultFindings.AddRange(attempt.FoldFindings);
        if (attempt.UnobservedTargets.Count > 0)
        {
            resultFindings.Add(BuildUnobservedTargetFinding(attempt.UnobservedTargets, attempt.Request.DeletePaths));
        }

        // Written (not deleted) .cs files that no project contains had no compile check, whatever validateChanges was.
        if (_kernel.Solution is { } writtenSolution)
        {
            var writtenPaths = write.Succeeded.Select(p => (FilePathWrapper)p).Where(attempt.Request.Changes.ContainsKey);
            resultFindings.AddRange(UncheckedPathFindings.BuildUncheckedFindings(writtenSolution, writtenPaths));
        }

        // A failed or partial write throws here, after the rollback, the observed state, the attribution and the in-memory sync.
        // Its report is the passing one of the compile gate (RefusalReport), never compile diagnostics.
        if (write.Failed.Count > 0)
        {
            throw Failed(attempt, new WriteFailure(
                summary,
                write.Failed,
                SucceededFiles: write.Succeeded,
                NoOpFiles: write.NoOp.Count > 0 ? write.NoOp : null,
                RolledBackFiles: write.RolledBack.Count > 0 ? write.RolledBack : null,
                RollbackFailedFiles: write.RollbackFailed.Count > 0 ? write.RollbackFailed : null,
                PreImages: preImages,
                PostImages: write.PostImages,
                CreatedFiles: write.CreatedFiles,
                OtherData: resultFindings is { Count: > 0 } ? resultFindings : null,
                WorkspaceInSync: attempt.WorkspaceInSync,
                NeedsFullReload: attempt.NeedsFullReload,
                WorkspaceVersion: _kernel.Version,
                RefusalReport: attempt.ValidationReport));
        }

        if (attempt.LeftErrorsReport is { } left)
        {
            summary += $" The write left {left.Diagnostics.Count} new compiler error(s), listed in validationResult.";
        }

        return new ApplyChangesResult(write.Succeeded, summary,
            attempt.WorkspaceInSync, _kernel.Version, preImages, attempt.LeftErrorsReport ?? attempt.ValidationReport,
            write.NoOp.Count > 0 ? write.NoOp : null,
            OtherData: resultFindings is { Count: > 0 } ? resultFindings : null,
            NeedsFullReload: attempt.NeedsFullReload,
            PostImages: write.PostImages,
            CreatedFiles: write.CreatedFiles);
    }
}
