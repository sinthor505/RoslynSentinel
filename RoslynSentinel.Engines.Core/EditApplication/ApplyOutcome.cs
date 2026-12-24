using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Snippets;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Result of a validate-then-write-through call (see RefactoringStructuralTools/
/// AdvancedRefactoringTools ValidateAndApplyAsync). Exactly one of
/// <see cref="Error"/> or a written change (<see cref="ChangeId"/> non-null, when not a dry run)
/// is populated on success.
/// </summary>
/// <param name="ChangeId">
/// The undo handle. Null on error, on a dry run, and -> added for the run-398 A3 defect -> on a
/// successful apply whose operation blob could not be written, in which case
/// <paramref name="NotReversibleReason"/> is set. Withholding the handle in that case is
/// deliberate: previously one was issued regardless, so five tools returned handles
/// <c>UndoChange</c> could never resolve, which is strictly worse than returning none.
/// </param>
/// <param name="NotReversibleReason">
/// Non-null only when the change landed on disk but its undo record did not. Callers should
/// surface this in place of the usual "call UndoChange" note. The server also trips its
/// unrecoverable breaker in this case, so no further mutation is accepted this session.
/// </param>
/// <param name="Validation">
/// The compile-gate report, populated only when <paramref name="Error"/> is a
/// <see cref="FailureCode.ValidationFailed"/> rejection. Lets a caller correlate the structured
/// diagnostics with its own inputs (e.g. MoveMember matching diagnostic lines against the call-site
/// lines it rewrote from callSiteFixups) instead of re-parsing the error message text.
/// </param>
/// <param name="LineChanges">
/// Per-file lines added/removed (from the text diff of pre-image vs written content), populated for
/// dry runs and successful applies. Null on error. A tiny edit reporting hundreds of changed lines
/// is the visible signature of a whole-file reformat.
/// </param>
/// <param name="OtherData">
/// Non-fatal observations from the write chokepoint, copied from <c>ApplyChangesResult.OtherData</c> on a successful apply. Null on error, on a dry run, and when there are none. The one exception is an evaluation-only near-miss correction (<see cref="NearMissCorrection"/>): its findings are added after the apply's own, and are also present on a dry run that would have been corrected.
/// </param>
/// <param name="ReloadPending">
/// True on a successful apply that wrote a structural file (project, props, targets), so a full workspace reload was started in the
/// background: the workspace reports Loading until it ends and the next read waits for it. False on error, on a dry run, and for an ordinary source edit.
/// </param>
public record ApplyOutcome(
    string? ChangeId,
    ResultError? Error,
    bool DryRun,
    string? Diff = null,
    string? NotReversibleReason = null,
    DiagnosticReport? Validation = null,
    List<FileLineChange>? LineChanges = null,
    List<OtherDataItem>? OtherData = null,
    bool ReloadPending = false
);
