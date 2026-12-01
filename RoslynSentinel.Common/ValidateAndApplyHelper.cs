using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Common;

/// <summary>
/// Shared implementation of the validate-then-write-through pattern used by both
/// RefactoringStructuralTools (Basic) and AdvancedRefactoringTools (Advanced) -> previously
/// duplicated verbatim in each. Validates proposed changes against the current in-memory
/// solution and, unless <paramref name="dryRun"/> is set, writes them straight to disk via
/// <see cref="IWorkspaceManager.ApplyProposedChangesAsync"/> (write-through -> no
/// intermediate staging step). Rolls back any already-written files if a multi-file change
/// partially fails, so a change never lands half-applied.
/// </summary>
public static class ValidateAndApplyHelper
{
    /// <summary>
    /// Names the files a failed compile gate reports new errors in that the edit did not change, so the caller can
    /// say which other files still use what the edit removed or renamed. Returns null when every such file was edited.
    /// </summary>
    /// <param name="atomicRouteHint">Optional wording for the one-call route; defaults to a batch or a call-site-updating refactoring tool.</param>
    public static string? DescribeUntouchedFileErrors(IEnumerable<string> editedFilePaths, IEnumerable<string?> diagnosticFilePaths, string? atomicRouteHint = null)
    {
        var edited = editedFilePaths.Select(NormalizeSeparators).ToList();
        var untouched = diagnosticFilePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => NormalizeSeparators(p!))
            .Where(p => !edited.Any(e => SameFile(e, p)))
            .Select(p => Path.GetFileName(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (untouched.Count == 0)
        {
            return null;
        }

        var shown = string.Join(", ", untouched.Take(5));
        var more = untouched.Count > 5 ? $" and {untouched.Count - 5} more" : string.Empty;
        var route = atomicRouteHint ?? "a batch with one item per file (each item has its own filePath), or a refactoring tool that updates call sites";
        return $"The new errors are in file(s) this edit did not change: {shown}{more}. They still use what this edit removed or renamed. " +
            // Facts and options only: the imperative "Make the change and every affected use in ONE call" steered models to
            // edit callers in tasks that require them unchanged (WideningRejectedByGate, 2026-11-23 overnight runs).
            $"Options: an edit that leaves those uses compiling, or one call that carries this edit and every affected use: {route}.";

        static string NormalizeSeparators(string path) => path.Trim().Replace('/', '\\');

        // A workspace-relative path matches an absolute one when the absolute path ends with it.
        static bool SameFile(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            bool aRooted = Path.IsPathRooted(a);
            bool bRooted = Path.IsPathRooted(b);
            if (aRooted != bRooted)
            {
                var (absolute, relative) = aRooted ? (a, b) : (b, a);
                return absolute.EndsWith("\\" + relative, StringComparison.OrdinalIgnoreCase);
            }

            if (!aRooted)
            {
                return false;
            }

            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                return false;
            }
        }
    }

    public static async Task<ApplyOutcome> ValidateAndApplyAsync(
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        string operationName,
        bool dryRun = false,
        bool returnDiff = false,
        IProgress<EngineProgress>? progress = default,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        Func<DiagnosticReport, CancellationToken, Task<string>>? describeValidationFailure = null,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null,
        // Deliberate deviation from the chokepoint's default-None pattern (owner decision 2026-11-09):
        // engine tools opt in to the stale-read guard once, here. The Quiet value refuses an
        // observed-then-changed target but does not add the "not read first" finding, because engine
        // tools edit many files.
        StaleReadPolicy staleReadPolicy = StaleReadPolicy.RefuseIfObservedStaleQuiet,
        // Edit-impact report (EditImpactGate.Describer in Engines.Basic; Common cannot call an engine). A non-null Text
        // replaces the untouched-file sentence, which it already covers; null keeps DescribeUntouchedFileErrors as the fallback.
        // StructuredDetail (untyped items, because Common cannot name the engine's EditImpactDetail) becomes
        // errorData.structuredDetail of the rejection; null keeps the compiler diagnostics there, as before.
        Func<DiagnosticReport, CancellationToken, Task<(string? Text, IReadOnlyList<object>? StructuredDetail)>>? describeEditImpact = null,
        // Records the call's EditEffects (ToolCallContext.Current?.RecordEffect). Runs only for a real apply that passed the compile gate,
        // immediately before the write chokepoint, which commits the effects only if the write stands (never on a dry run or a refusal).
        Action? recordEffects = null,
        // EVALUATION (NearMissOptions.AutoCorrect): builds a corrected changeset for a rejected compile gate (NearMissDetector.BuildCorrection in
        // Engines.Basic; Common cannot call an engine) or returns null for no correction. The helper re-validates the corrected changes and, when
        // expectedEdits is set, re-checks them for collateral change; a correction that fails either is dropped and the normal rejection stands.
        // A correction that lands is surfaced as findings on the success outcome (dry run included) and recorded as applied only on a real write.
        // TODO no caller passes tryAutoCorrect yet: the helper-based tools (Member, MethodSignature, MoveMember, refactorings) call EditImpactGate.Describer only; wire them like ReplaceSnippet (NearMissAutoCorrector) if the eval arms need auto-correction there
        Func<DiagnosticReport, CancellationToken, Task<NearMissCorrection?>>? tryAutoCorrect = null,
        // Forwarded to the chokepoint: writes the given text byte-exact (skips only EOL/BOM normalization; every other guard still applies). For MoveFile.
        bool verbatim = false,
        // The committed solution, or a candidate derived from it, that the caller already compiled exactly `changes` (and removePaths/deletePaths) against, error-free. When the workspace's committed
        // solution is still that same instance, this helper skips its own whole-set compile; otherwise (the workspace moved on) it compiles as usual. Everything
        // else still runs: pre-images, expectedEdits tripwire, dry run, MarkGatePassed (so the chokepoint re-validates after a foreign write), and the chokepoint's own
        // drift, stale-read, EOL and ledger checks. For MoveFile(copyAndObsolete), whose migration ends with a clean compile of the exact set. Null (default) = always compile.
        Solution? preValidatedAgainst = null)
    {
        // The pre-images feed the per-file changed-line counts and the collateral-change tripwire below.
        // EOL conversion is done by the chokepoint (PersistentWorkspaceManager.ApplyProposedChangesAsync).
        Dictionary<string, string?> beforeTexts;
        try
        {
            beforeTexts = await ReadBeforeTextsAsync(
                workspaceManager, changes.Keys.Select(k => (string)k).Concat((deletePaths ?? []).Select(k => (string)k)), cancellationToken);
        }
        // TODO cancellation: ToolErrorMapper maps OCE to a Cancelled result; decide rethrow vs result; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
        catch (Exception ex)
        {
            logger.LogError(ex, "ValidateAndApply pre-image read failed for {OperationName}", operationName);
            return new ApplyOutcome(null, ToolErrorMapper.ToResultError(ex, workspaceManager, $"{operationName} pre-image read"), dryRun);
        }

        // Write-path tripwire for post-edit reformatting, run before the compile gate so a dry run
        // reports it too: when a caller passes expectedEdits, the edits it proposed must explain the
        // proposed text of each existing file. A mismatch means text the edits did not touch was
        // rewritten (see docs/current/plans/plan_movemember_collateral_change_tripwire.md).
        if (expectedEdits != null)
        {
            var collateralViolations = new List<CollateralChangeViolation>();
            foreach (var (key, edits) in expectedEdits)
            {
                if (!changes.TryGetValue(key, out var proposedText))
                {
                    continue;
                }

                var preImage = beforeTexts.GetValueOrDefault((string)key);
                if (preImage == null)
                {
                    continue;
                }

                var violation = CollateralChangeGuard.Check((string)key, preImage, proposedText, edits);
                if (violation != null)
                {
                    collateralViolations.Add(violation);
                }
            }

            if (collateralViolations.Count > 0)
            {
                logger.LogWarning("{OperationName} refused: edits do not explain the proposed text of {Count} file(s)", operationName, collateralViolations.Count);
                return new ApplyOutcome(null, new ResultError(
                    ToolErrorCode.CollateralChangeRefused,
                    CollateralChangeGuard.BuildMessage(operationName, collateralViolations),
                    StructuredDetail: collateralViolations.Cast<object>().ToList()), dryRun);
            }
        }

        IReadOnlyCollection<FilePathWrapper>? allRemovePaths;
        DiagnosticReport validation;
        try
        {
            // Files actually being deleted from disk also need their Document dropped from the
            // candidate solution before compiling -> same reasoning as removePaths (a rename's old
            // path), just via a different route (an on-disk delete instead of a superseding write).
            allRemovePaths = deletePaths == null
                ? removePaths
                : (removePaths ?? []).Concat(deletePaths).ToList();
            var skipCompile = preValidatedAgainst is not null
                && ReferenceEquals(await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken), preValidatedAgainst);
            validation = skipCompile
                ? new DiagnosticReport(false, [])
                : await validationEngine.ValidateChangesAsync(changes, allRemovePaths, cancellationToken);
        }
        // TODO cancellation: ToolErrorMapper maps OCE to a Cancelled result; decide rethrow vs result; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
        catch (Exception ex)
        {
            logger.LogError(ex, "ValidateAndApply pre-validate failed for {OperationName}", operationName);
            return new ApplyOutcome(null, ToolErrorMapper.ToResultError(ex, workspaceManager, $"{operationName} pre-validate"), dryRun);
        }

        // Eval-only auto-correction. `changes` is reassigned to the corrected COPY on success; the caller's dictionary is never mutated.
        NearMissCorrection? correction = null;
        if (validation.IsError && tryAutoCorrect != null)
        {
            correction = await TryAutoCorrectAsync(validationEngine, logger, operationName, tryAutoCorrect, validation, changes, expectedEdits, allRemovePaths, cancellationToken);
            if (correction != null)
            {
                changes = correction.CorrectedChanges;
            }
        }

        if (correction is null && validation.IsError)
        {
            var rejection = await BuildValidationRejectionAsync(operationName, validation, changes, workspaceManager, describeValidationFailure, describeEditImpact, cancellationToken);
            return new ApplyOutcome(null, rejection, dryRun, Validation: validation);
        }

        // The chokepoint re-runs this gate if another agent writes before this change lands.
        ToolCallContext.Current?.MarkGatePassed(allRemovePaths);

        if (dryRun)
        {
            var previewDiff = returnDiff ? await BuildDiffAsync(workspaceManager, changes, cancellationToken) : null;
            return new ApplyOutcome(null, null, true, previewDiff,
                LineChanges: ComputeLineChanges(changes, deletePaths, p => beforeTexts.GetValueOrDefault(p)),
                Findings: MergeFindings(null, correction?.Findings));
        }

        recordEffects?.Invoke();
        var applyResult = await workspaceManager.ApplyProposedChangesAsync(
            // The chokepoint keeps its Dictionary parameter by design (plan_document_changeset_type, Decision 10), so copy the read-only input.
            new DocumentChangeSet(changes), retryCount: 3, validateChanges: false, rollbackOnPartialFailure: true,
            progress: progress, cancellationToken: cancellationToken, deletePaths: deletePaths,
            operationLabel: operationName,
            staleReadPolicy: staleReadPolicy,
            verbatim: verbatim);

        if (applyResult.IsError)
        {
            // The chokepoint's own EOL backstop reports RefusalCode; surface it as its distinct code.
            var applyError = WriteRefusal.TryMap(operationName, applyResult, out var mappedRefusal, WriteRefusal.LedgerOf(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager)))
                ? mappedRefusal
                : applyResult.RefusalCode != null
                    ? new ResultError(applyResult.RefusalCode, applyResult.Summary)
                    : new ResultError(applyResult.Code!, $"{operationName} apply failed", Detail: applyResult.Summary);
            // ConcurrentEditRefused's Summary already names the writer, so the lookup is skipped for it.
            var refusedPaths = applyResult.RefusalCode == ToolErrorCode.ConcurrentEditRefused
                ? Array.Empty<string>()
                : applyResult.FailedFiles.Keys.Select(k => k.ToString());
            var refusalFindings = EditAttributionFindings.ForCurrentCaller(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager), refusedPaths);
            return new ApplyOutcome(null, applyError with { Findings = refusalFindings.Count > 0 ? refusalFindings.ToList() : null }, false);
        }

        // The write stands, so each substitution of the correction is recorded as applied (a dry run or a refused write records nothing).
        var successFindings = MergeFindings(applyResult.Findings, correction?.Findings);
        foreach (var substitution in correction?.Substitutions ?? [])
        {
            NearMissRecorder.Record(substitution);
        }

        var changeId = Guid.NewGuid().ToString("n")[..8];
        var blob = await OperationBlobWriter.WriteApplyBlobAsync(
            operationName, changeId, applyResult, workspaceManager.GetSolutionRoot(), logger);

        if (!ChangedContentOptions.InlineOnApply && applyResult.SucceededFiles.Count > 0)
        {
            DetachChangedFiles(changes);
        }

        var appliedDiff = returnDiff ? BuildDiffFromPreImages(changes, applyResult.PreImages) : null;
        var lineChanges = ComputeLineChanges(changes, deletePaths, p =>
            applyResult.PreImages != null && applyResult.PreImages.TryGetValue(p, out var pre) ? pre : beforeTexts.GetValueOrDefault(p));

        // The blob-integrity invariant, enforced where both facts are known at once: an apply that
        // wrote files and issues a changeId must have a resolvable blob. This return value used to
        // be discarded entirely, which is why run 20260910-013550-398 saw status:"applied" with a
        // confident undo instruction and no blob on disk.
        //
        // Deliberately not thrown: the files are already written, and reporting a landed edit as
        // failed would invite the model to retry it -> a corruption path worse than a missing undo
        // record. Instead the result tells the truth (applied, not reversible) and the breaker
        // refuses every subsequent mutation.
        // The direct call compiles only while IWorkspaceManager carries IUnrecoverableBreaker,
        // so a later role move fails at compile time instead of at runtime.
        if (blob.IsIntegrityFailure)
        {
            var reason = blob.Diagnostic ?? "the operation blob could not be written";
            workspaceManager.Trip(operationName, changeId, reason);

            // No changeId: one UndoChange cannot resolve is worse than none.
            return new ApplyOutcome(null, null, false, appliedDiff, reason, LineChanges: lineChanges, Findings: successFindings, ReloadPending: applyResult.NeedsFullReload);
        }

        // Nothing was written, so no changeId should be issued either. Previously one was minted
        // unconditionally, which meant any operation producing an empty change set -> most commonly
        // one that matched no target, e.g. ExtractInterface on a type with no extractable members,
        // which returns an empty dictionary rather than an error -> reported status:"applied" and
        // handed back a handle UndoChange could never resolve. Not an integrity failure (nothing
        // landed on disk), just a no-op, so the breaker deliberately stays untripped.
        //
        // Keyed on the apply result rather than on blob.Required: those diverge when there is no
        // solution root at all (in-memory test solutions), where files are written to the workspace
        // but no blob is applicable. Withholding the changeId there would misreport a real change.
        if (applyResult.SucceededFiles.Count == 0)
        {
            return new ApplyOutcome(null, null, false, appliedDiff,
                $"{operationName} produced no file changes, so nothing was written and there is " +
                "nothing to undo. If you expected a change, the operation matched no target.",
                LineChanges: lineChanges, Findings: successFindings, ReloadPending: applyResult.NeedsFullReload);
        }

        return new ApplyOutcome(changeId, null, false, appliedDiff, LineChanges: lineChanges, Findings: successFindings, ReloadPending: applyResult.NeedsFullReload);
    }

    // Builds the ValidationFailed rejection for a compile-gate failure (shared with tool-level gates; text unchanged).
    internal static async Task<ResultError> BuildValidationRejectionAsync(
        string operationName,
        DiagnosticReport validation,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IWorkspaceManager workspaceManager,
        Func<DiagnosticReport, CancellationToken, Task<string>>? describeValidationFailure,
        Func<DiagnosticReport, CancellationToken, Task<(string? Text, IReadOnlyList<object>? StructuredDetail)>>? describeEditImpact,
        CancellationToken cancellationToken)
    {
        var detail = validation.Diagnostics;
        var (impactText, impactDetail) = describeEditImpact != null ? await describeEditImpact(validation, cancellationToken) : (null, null);
        var untouchedText = impactText ?? DescribeUntouchedFileErrors(changes.Keys.Select(k => (string)k), detail.Select(d => d.FilePath.ToString()));
        var detailString = describeValidationFailure != null
            ? await describeValidationFailure(validation, cancellationToken)
            : validation.Diagnostics.ToJson();
        var validationError = new ResultError(
            ToolErrorCode.ValidationFailed,
            $"{operationName}: the change was valid and matched its target(s), but introduces new compiler errors - change not applied. " +
            (impactText is null ? (untouchedText is null ? "" : untouchedText + " ") : impactText.TrimEnd()) +
            (impactText is null ? "Fix the issue(s) below and retry." : ""),
            detailString,
            impactDetail ?? detail.Cast<object>().ToList());
        // Foreign-agent findings for the files that failed the compile gate; null when there are none so single-agent output is unchanged.
        var validationFindings = EditAttributionFindings.ForCurrentCaller(
            WorkspaceRoles.Of<IEditAttributionLedgerProvider>(workspaceManager), detail.Select(d => d.FilePath.ToString()));
        return validationError with { Findings = validationFindings.Count > 0 ? validationFindings.ToList() : null };
    }

    // The apply's own findings followed by the correction's; the existing list unchanged (null stays null) when there is no correction.
    private static List<Finding>? MergeFindings(List<Finding>? existing, IReadOnlyList<Finding>? correctionFindings)
    {
        if (correctionFindings is null || correctionFindings.Count == 0)
        {
            return existing;
        }

        var merged = existing is null ? [] : new List<Finding>(existing);
        merged.AddRange(correctionFindings);
        return merged;
    }

    /// <summary>
    /// Asks <paramref name="tryAutoCorrect"/> for a corrected changeset for the rejected report and returns it only when it can be trusted: it covers
    /// exactly the files of <paramref name="changes"/>, its spans explain every difference from the proposed text when <paramref name="expectedEdits"/>
    /// is set (the spans are in proposed-text positions, so the check runs on the proposed text as the pre-image, after the check that already
    /// explained it), and it validates clean. Any failure other than cancellation returns null, so the caller builds the normal rejection from the original report.
    /// </summary>
    private static async Task<NearMissCorrection?> TryAutoCorrectAsync(
        ValidationEngine validationEngine,
        ILogger logger,
        string operationName,
        Func<DiagnosticReport, CancellationToken, Task<NearMissCorrection?>> tryAutoCorrect,
        DiagnosticReport rejected,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits,
        IReadOnlyCollection<FilePathWrapper>? removePaths,
        CancellationToken cancellationToken)
    {
        try
        {
            var correction = await tryAutoCorrect(rejected, cancellationToken);
            if (correction is null)
            {
                return null;
            }

            var corrected = correction.CorrectedChanges;
            if (corrected.Count != changes.Count || changes.Keys.Any(k => !corrected.ContainsKey(k)))
            {
                logger.LogWarning("{OperationName}: near-miss correction dropped, it does not cover the files of the proposed change", operationName);
                return null;
            }

            if (expectedEdits != null && !correction.SpansExplainCorrectedText(changes))
            {
                logger.LogWarning("{OperationName}: near-miss correction dropped, its spans do not explain the corrected text of a file", operationName);
                return null;
            }

            var revalidated = await validationEngine.ValidateChangesAsync(corrected, removePaths, cancellationToken);
            return revalidated.IsError ? null : correction;
        }
        // The correction is an optional extra on a rejection that is about to be reported: a failure of it must not replace that rejection.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{OperationName}: near-miss correction failed, reporting the original rejection", operationName);
            return null;
        }
    }

    /// <summary>The name the written files are detached under: the payload lands at <c>successData.changedFiles</c> in the result store.</summary>
    public const string ChangedFilesPayloadName = "changedFiles";

    /// <summary>
    /// Declares the updated text of every written file as the stored (not inline) <c>successData.changedFiles</c> payload of
    /// the current call, one <see cref="ChangedFile"/> per entry. A no-op when no <see cref="ToolCallContext"/> is set.
    /// A name can be detached once per call, but a tool may apply several batches in one call (per-project loops such as
    /// QualifyCrefs and the test-category apply), so later batches append to the list the first one detached.
    /// </summary>
    public static void DetachChangedFiles(IReadOnlyDictionary<FilePathWrapper, string> changes)
    {
        var context = ToolCallContext.Current;
        if (context is null || changes.Count == 0)
        {
            return;
        }

        var rows = changes.Select(entry => new ChangedFile((string)entry.Key, entry.Value)).ToList();
        // The batches of one call are applied one after another, so the list needs no lock.
        if (context.Detached.FirstOrDefault(detached => detached.Name == ChangedFilesPayloadName).Payload is List<ChangedFile> existing)
        {
            existing.AddRange(rows);
            return;
        }

        context.Detach(ChangedFilesPayloadName, rows);
    }

    /// <summary>
    /// Reads each path's current text: the committed workspace document when there is one (what the
    /// tool computed its edit against), otherwise the file on disk, otherwise null (a brand-new file).
    /// </summary>
    internal static async Task<Dictionary<string, string?>> ReadBeforeTextsAsync(
        IWorkspaceManager workspaceManager,
        IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Solution? solution = null;
        foreach (var path in paths)
        {
            if (result.ContainsKey(path))
            {
                continue;
            }

            // The workspace document first: it is the text the tool actually computed its edit
            // against, and it also covers in-memory solutions whose paths are not real disk files.
            // Disk is the fallback for files that are not workspace documents.
            solution ??= await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var docId = solution.GetDocumentIdsWithFilePath(path).FirstOrDefault();
            if (docId != null)
            {
                result[path] = (await solution.GetDocument(docId)!.GetTextAsync(cancellationToken)).ToString();
            }
            else if (File.Exists(path))
            {
                result[path] = await File.ReadAllTextAsync(path, cancellationToken);
            }
            else
            {
                result[path] = null;
            }
        }

        return result;
    }

    /// <summary>
    /// Per-file added/removed line counts for every written file, then every deleted file (whose
    /// every line counts as removed).
    /// </summary>
    private static List<FileLineChange> ComputeLineChanges(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        Func<string, string?> beforeLookup)
    {
        var stats = new List<FileLineChange>();
        foreach (var (path, after) in changes)
        {
            stats.Add(FileLineChange.Compute(path, beforeLookup(path), after));
        }

        foreach (var path in deletePaths ?? [])
        {
            var before = beforeLookup(path);
            if (before != null)
            {
                stats.Add(FileLineChange.Compute(path, before, string.Empty));
            }
        }

        return stats;
    }

    /// <summary>
    /// Per-file added/removed line counts of <paramref name="changes"/> against each file's current text, for the preview-only
    /// (autoStage=false) path that has the proposed new text but no <see cref="ApplyOutcome"/>. The pre-image is read like
    /// <see cref="BuildDiffAsync"/> does (committed workspace document, else disk); a path that is neither is a new file (null before).
    /// </summary>
    public static async Task<List<FileLineChange>> ComputeLineChangesAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken)
    {
        var beforeTexts = await ReadBeforeTextsAsync(workspaceManager, changes.Keys.Select(k => (string)k), cancellationToken);
        return ComputeLineChanges(changes, null, p => beforeTexts.GetValueOrDefault(p));
    }

    public static async Task<string> BuildDiffAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken)
    {
        var solution = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var parts = new List<string>();
        foreach (var (path, newText) in changes)
        {
            var docId = solution.GetDocumentIdsWithFilePath(path).FirstOrDefault();
            string before = "";
            if (docId != null)
            {
                var doc = solution.GetDocument(docId);
                before = (await doc!.GetTextAsync(cancellationToken)).ToString();
            }
            else if (File.Exists(path))
            {
                before = await File.ReadAllTextAsync(path, cancellationToken);
            }
            parts.Add($"--- {path}\n{DiffEngine.CreateDiff(before, newText)}");
        }
        return string.Join("\n", parts);
    }

    public static string BuildDiffFromPreImages(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<string, string?>? preImages)
    {
        var parts = new List<string>();
        foreach (var (path, newText) in changes)
        {
            string before = preImages != null && preImages.TryGetValue(path, out var pre) && pre != null ? pre : "";
            parts.Add($"--- {path}\n{DiffEngine.CreateDiff(before, newText)}");
        }
        return string.Join("\n", parts);
    }
}
