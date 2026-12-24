using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Snippets;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Instance form of the validate-then-write-through pattern in <see cref="ValidateAndApplyHelper"/>: validates proposed
/// changes against the current in-memory solution and, unless dryRun is set, writes them straight to disk via
/// <see cref="IWorkspaceManager.ApplyProposedChangesAsync"/>, rolling back already-written files if a multi-file change
/// partially fails. Holds the edit-attribution ledger provider so the role is injected instead of looked up per call.
/// <paramref name="rejectionDescriber"/> supplies the text of a compile rejection for each delegate the caller leaves null.
/// </summary>
public class ValidateAndApplyService(IEditAttributionLedgerProvider? ledgers, IValidationRejectionDescriber? rejectionDescriber = null)
{
    private readonly IEditAttributionLedgerProvider? _ledgers = ledgers;
    private readonly IValidationRejectionDescriber? _rejectionDescriber = rejectionDescriber;

    [Obsolete("Use WriteValidatedAsync")]
    public Task<ApplyOutcome> ValidateAndApplyAsync(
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
        Func<DiagnosticReport, CancellationToken, Task<ValidationFailureText>>? describeValidationFailure = null,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null,
        StaleReadPolicy staleReadPolicy = StaleReadPolicy.RefuseIfObservedStaleQuiet,
        Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>>? describeEditImpact = null,
        Action? recordEffects = null,
        Func<DiagnosticReport, CancellationToken, Task<NearMissCorrection?>>? tryAutoCorrect = null,
        bool verbatim = false,
        Solution? preValidatedAgainst = null,
        bool createsFiles = false) =>
        ValidateAndApplyCoreAsync(
            throwOnFailure: false,
            validationEngine: validationEngine,
            workspaceManager: workspaceManager,
            logger: logger,
            changes: changes,
            operationName: operationName,
            dryRun: dryRun,
            returnDiff: returnDiff,
            progress: progress,
            removePaths: removePaths,
            cancellationToken: cancellationToken,
            deletePaths: deletePaths,
            describeValidationFailure: describeValidationFailure,
            expectedEdits: expectedEdits,
            staleReadPolicy: staleReadPolicy,
            describeEditImpact: describeEditImpact,
            recordEffects: recordEffects,
            tryAutoCorrect: tryAutoCorrect,
            verbatim: verbatim,
            preValidatedAgainst: preValidatedAgainst,
            createsFiles: createsFiles);

    private async Task<ApplyOutcome> ValidateAndApplyCoreAsync(
        bool throwOnFailure,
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
        Func<DiagnosticReport, CancellationToken, Task<ValidationFailureText>>? describeValidationFailure = null,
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
        Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>>? describeEditImpact = null,
        // Records the call's EditEffects (ToolCallContext.Current?.RecordEffect). Runs only for a real apply that passed the compile gate,
        // immediately before the write chokepoint, which commits the effects only if the write stands (never on a dry run or a refusal).
        Action? recordEffects = null,
        // EVALUATION (NearMissOptions.AutoCorrect): builds a corrected changeset for a rejected compile gate (NearMissDetector.BuildCorrection in
        // Engines.Basic; Common cannot call an engine) or returns null for no correction. The helper re-validates the corrected changes and, when
        // expectedEdits is set, re-checks them for collateral change; a correction that fails either is dropped and the normal rejection stands.
        // A correction that lands is surfaced as findings on the success outcome (dry run included) and recorded as applied only on a real write.
        // TODO: no caller passes tryAutoCorrect yet: the helper-based tools (Member, MethodSignature, MoveMember, refactorings) call EditImpactGate.Describer only; wire them like ReplaceSnippet (NearMissAutoCorrector) if the eval arms need auto-correction there
        Func<DiagnosticReport, CancellationToken, Task<NearMissCorrection?>>? tryAutoCorrect = null,
        // Forwarded to the chokepoint: writes the given text byte-exact (skips only EOL/BOM normalization; every other guard still applies). For MoveFile.
        bool verbatim = false,
        // The committed solution, or a candidate derived from it, that the caller already compiled exactly `changes` (and removePaths/deletePaths) against, error-free. When the workspace's committed
        // solution is still that same instance, this helper skips its own whole-set compile; otherwise (the workspace moved on) it compiles as usual. Everything
        // else still runs: pre-images, expectedEdits tripwire, dry run, MarkGatePassed (so the chokepoint re-validates after a foreign write), and the chokepoint's own
        // drift, stale-read, EOL and ledger checks. For MoveFile(copyAndObsolete), whose migration ends with a clean compile of the exact set. Null (default) = always compile.
        Solution? preValidatedAgainst = null,
        // True for a caller whose change set legitimately creates files (MoveFile, MoveType, ExtractClass, GenerateMapping, ...). False (default) refuses a created file (null pre-image) whose
        // bare name equals a loaded document's, which is what a tool that meant to edit an existing file produces when its path did not resolve. Change sets that delete or remove a path
        // (renames and moves) are not checked. Last in the list so no positional call shifts.
        bool createsFiles = false)
    {
        // The pre-images feed the per-file changed-line counts and the collateral-change tripwire below.
        // EOL conversion is done by the chokepoint (PersistentWorkspaceManager.ApplyProposedChangesAsync).
        Dictionary<string, string?> beforeTexts;
        try
        {
            beforeTexts = await ValidateAndApplyHelper.ReadBeforeTextsAsync(
                workspaceManager, changes.Keys.Select(k => (string)k).Concat((deletePaths ?? []).Select(k => (string)k)), cancellationToken);
        }
        // TODO: cancellation: ToolErrorMapper maps OCE to a Cancelled result; decide rethrow vs result; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
        catch (Exception ex)
        {
            logger.LogError(ex, "ValidateAndApply pre-image read failed for {OperationName}", operationName);
            var error = ToolErrorDetail.ToResultError(ex, $"{operationName} pre-image read");
            return Fail(throwOnFailure, error with { Facts = ex is RoslynSentinel.Common.EngineHints.IHasFacts h ? h.Facts : [] }, dryRun);
        }

        if (!createsFiles && removePaths is not { Count: > 0 } && deletePaths is not { Count: > 0 })
        {
            var newFilePaths = changes.Keys.Select(k => (string)k).Where(k => beforeTexts.GetValueOrDefault(k) is null).ToList();
            if (newFilePaths.Count > 0)
            {
                var sameNamed = await FindSameNamedExistingDocumentAsync(workspaceManager, newFilePaths, cancellationToken);
                if (sameNamed is { } hit)
                {
                    logger.LogWarning("{OperationName} refused: new file '{NewPath}' has the file name of the loaded document '{ExistingPath}'", operationName, hit.NewPath, hit.ExistingPath);
                    var refusal = new NotFoundException(
                        $"{operationName}: the change set creates '{hit.NewPath}', but the loaded document '{hit.ExistingPath}' has the same file name. Options: edit the existing file by passing its path '{hit.ExistingPath}', or create '{hit.NewPath}' as a new file in its own call.",
                        MissingTargetKinds.Document, hit.ExistingPath)
                    {
                        Facts = [new ExistingFileNameHint(hit.NewPath, hit.ExistingPath)],
                    };
                    return Fail(throwOnFailure, ToolErrorDetail.ToResultError(refusal, $"{operationName} new-file check"), dryRun);
                }
            }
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
                return Fail(throwOnFailure, new ResultError(
                    FailureCode.CollateralChangeRefused,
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
        // TODO: cancellation: ToolErrorMapper maps OCE to a Cancelled result; decide rethrow vs result; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
        catch (Exception ex)
        {
            logger.LogError(ex, "ValidateAndApply pre-validate failed for {OperationName}", operationName);
            var error = ToolErrorDetail.ToResultError(ex, $"{operationName} pre-validate");
            return Fail(throwOnFailure, error with { Facts = ex is RoslynSentinel.Common.EngineHints.IHasFacts h ? h.Facts : [] }, dryRun);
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
            // A caller's own delegate wins; the injected describer fills only the ones left null.
            if (_rejectionDescriber is { } describer)
            {
                describeValidationFailure ??= (report, ct) => describer.DescribeLookupAsync(report, changes, ct);
                describeEditImpact ??= (report, ct) => describer.DescribeImpactAsync(workspaceManager, report, changes, removePaths, deletePaths, ct);
            }

            var rejection = await BuildValidationRejectionAsync(operationName, validation, changes, workspaceManager, describeValidationFailure, describeEditImpact, cancellationToken);
            return Fail(throwOnFailure, rejection, dryRun, validation: validation);
        }

        // The chokepoint re-runs this gate if another agent writes before this change lands.
        OperationContext.Current?.MarkGatePassed(allRemovePaths);

        if (dryRun)
        {
            var previewDiff = returnDiff ? await ValidateAndApplyHelper.BuildDiffAsync(workspaceManager, changes, cancellationToken) : null;
            // A real apply gets this warning from the write chokepoint; a dry run never reaches it.
            var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var uncheckedFindings = ValidationEngine.BuildUncheckedFindings(committed, changes.Keys);
            return new ApplyOutcome(null, null, true, previewDiff,
                LineChanges: ValidateAndApplyHelper.ComputeLineChanges(changes, deletePaths, p => beforeTexts.GetValueOrDefault(p)),
                OtherData: OtherDataItem.Merge(OtherDataItem.Merge(null, uncheckedFindings), correction?.Findings));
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
            // validateChanges is false on this write, so the error is never a compile rejection and TryMap always maps it.
            WriteRefusal.TryMap(operationName, applyResult, out var applyError, WriteRefusal.LedgerOf(_ledgers));
            // ConcurrentEditRefused's Summary already names the writer, so the lookup is skipped for it.
            var refusedPaths = applyResult.RefusalCode == FailureCode.ConcurrentEditRefused
                ? Array.Empty<string>()
                : applyResult.FailedFiles.Keys.Select(k => k.ToString());
            var refusalFindings = EditAttributionFindings.ForCurrentCaller(_ledgers, refusedPaths);
            return Fail(throwOnFailure, applyError with { OtherData = refusalFindings.Count > 0 ? refusalFindings.ToList() : null }, false, failure: WriteFailure.From(applyResult));
        }

        // The write stands, so each substitution of the correction is recorded as applied (a dry run or a refused write records nothing).
        var successFindings = OtherDataItem.Merge(applyResult.OtherData, correction?.Findings);
        foreach (var substitution in correction?.Substitutions ?? [])
        {
            NearMissRecorder.Record(substitution);
        }

        var changeId = Guid.NewGuid().ToString("n")[..8];
        var blob = await OperationBlobWriter.WriteApplyBlobAsync(
            operationName, changeId, applyResult, workspaceManager.GetSolutionRoot(), logger);

        if (!ChangedContentOptions.InlineOnApply && applyResult.SucceededFiles.Count > 0)
        {
            ValidateAndApplyHelper.RecordChangedFiles(changes);
        }

        var appliedDiff = returnDiff ? ValidateAndApplyHelper.BuildDiffFromPreImages(changes, applyResult.PreImages) : null;
        var lineChanges = ValidateAndApplyHelper.ComputeLineChanges(changes, deletePaths, p =>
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
        // The call goes through IWorkspaceManager.Breakers.Unrecoverable, the one unrecoverable breaker object.
        if (blob.IsIntegrityFailure)
        {
            var reason = blob.Diagnostic ?? "the operation blob could not be written";
            workspaceManager.Breakers.Unrecoverable.Trip(operationName, changeId, reason);

            // No changeId: one UndoChange cannot resolve is worse than none.
            return new ApplyOutcome(null, null, false, appliedDiff, reason, LineChanges: lineChanges, OtherData: successFindings, ReloadPending: applyResult.NeedsFullReload);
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
                LineChanges: lineChanges, OtherData: successFindings, ReloadPending: applyResult.NeedsFullReload);
        }

        return new ApplyOutcome(changeId, null, false, appliedDiff, LineChanges: lineChanges, OtherData: successFindings, ReloadPending: applyResult.NeedsFullReload);
    }

    /// <summary>
    /// Same as ValidateAndApplyAsync, but a failure throws an IWriteFailure exception, so a returned outcome means success.
    /// </summary>
    public Task<ApplyOutcome> WriteValidatedAsync(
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
        Func<DiagnosticReport, CancellationToken, Task<ValidationFailureText>>? describeValidationFailure = null,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null,
        StaleReadPolicy staleReadPolicy = StaleReadPolicy.RefuseIfObservedStaleQuiet,
        Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>>? describeEditImpact = null,
        Action? recordEffects = null,
        Func<DiagnosticReport, CancellationToken, Task<NearMissCorrection?>>? tryAutoCorrect = null,
        bool verbatim = false,
        Solution? preValidatedAgainst = null,
        bool createsFiles = false) =>
        ValidateAndApplyCoreAsync(
            throwOnFailure: true,
            validationEngine: validationEngine,
            workspaceManager: workspaceManager,
            logger: logger,
            changes: changes,
            operationName: operationName,
            dryRun: dryRun,
            returnDiff: returnDiff,
            progress: progress,
            removePaths: removePaths,
            cancellationToken: cancellationToken,
            deletePaths: deletePaths,
            describeValidationFailure: describeValidationFailure,
            expectedEdits: expectedEdits,
            staleReadPolicy: staleReadPolicy,
            describeEditImpact: describeEditImpact,
            recordEffects: recordEffects,
            tryAutoCorrect: tryAutoCorrect,
            verbatim: verbatim,
            preValidatedAgainst: preValidatedAgainst,
            createsFiles: createsFiles);

    /// <summary>
    /// Ends a failed write. Without <paramref name="throwOnFailure"/> it returns the outcome that carries <paramref name="error"/>
    /// (today's value). With it, it throws the exception of <see cref="WriteFailureExceptions.From(ResultError, WriteFailure)"/>
    /// built from <paramref name="failure"/>, or, when none is given, from <paramref name="error"/> and <paramref name="validation"/>.
    /// </summary>
    private static ApplyOutcome Fail(bool throwOnFailure, ResultError error, bool dryRun, WriteFailure? failure = null, DiagnosticReport? validation = null)
    {
        if (!throwOnFailure)
        {
            return new ApplyOutcome(null, error, dryRun, Validation: validation);
        }

        throw WriteFailureExceptions.From(error, failure ?? new WriteFailure(error.Message, new Dictionary<FilePathWrapper, string>(), Diagnostics: validation) { Facts = error.Facts });
    }

    // Builds the ValidationFailed rejection for a compile-gate failure (shared with tool-level gates; text unchanged).
    internal async Task<ResultError> BuildValidationRejectionAsync(
        string operationName,
        DiagnosticReport validation,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IWorkspaceManager workspaceManager,
        Func<DiagnosticReport, CancellationToken, Task<ValidationFailureText>>? describeValidationFailure,
        Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>>? describeEditImpact,
        CancellationToken cancellationToken)
    {
        var detail = validation.Diagnostics;
        var impact = describeEditImpact != null ? await describeEditImpact(validation, cancellationToken) : ImpactDescription.Empty;
        var impactText = impact.Text;
        var untouchedText = impactText ?? ValidateAndApplyHelper.DescribeUntouchedFileErrors(changes.Keys.Select(k => (string)k), detail.Select(d => d.FilePath.ToString()));
        var lookup = describeValidationFailure != null
            ? await describeValidationFailure(validation, cancellationToken)
            : ValidationFailureText.TextOnly(validation.Diagnostics.ToJson());
        var validationError = new ResultError(
            FailureCode.ValidationFailed,
            $"{operationName}: the change was valid and matched its target(s), but introduces new compiler errors - change not applied. " +
            (impactText is null ? (untouchedText is null ? "" : untouchedText + " ") : impactText.TrimEnd()) +
            (impactText is null ? "Fix the issue(s) below and retry." : ""),
            lookup.Text,
            impact.StructuredDetail ?? detail.Cast<object>().ToList())
        {
            Facts = [.. impact.Facts, .. lookup.Facts],
        };
        // Foreign-agent findings for the files that failed the compile gate; null when there are none so single-agent output is unchanged.
        var validationFindings = EditAttributionFindings.ForCurrentCaller(
            _ledgers, detail.Select(d => d.FilePath.ToString()));
        return validationError with { OtherData = validationFindings.Count > 0 ? validationFindings.ToList() : null };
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

    // The first created path whose bare name equals a loaded document's (a different path), with that document's path; null when none does.
    private static async Task<(string NewPath, string ExistingPath)?> FindSameNamedExistingDocumentAsync(IWorkspaceManager workspaceManager, IReadOnlyList<string> newFilePaths, CancellationToken cancellationToken)
    {
        var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var loaded = committed.Projects.SelectMany(p => p.Documents).Select(d => d.FilePath).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var newPath in newFilePaths)
        {
            var name = Path.GetFileName(newPath);
            var existing = loaded.FirstInOrderOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase) && !string.Equals(p, newPath, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                return (newPath, existing);
            }
        }

        return null;
    }
}
