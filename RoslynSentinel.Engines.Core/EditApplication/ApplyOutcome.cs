using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Snippets;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Result of a successful validate-then-write-through call (see <see cref="ValidateAndApplyService.ValidateAndApplyAsync"/>).
/// A failure throws, so a returned outcome means success.
/// </summary>
/// <param name="ChangeId">
/// The undo handle. Null on a dry run, on a change that wrote nothing, and -> added for the run-398 A3 defect -> on an
/// apply whose operation blob could not be written; in the last two cases
/// <paramref name="NotReversibleReason"/> is set. Withholding the handle in that case is
/// deliberate: previously one was issued regardless, so five tools returned handles
/// <c>UndoChange</c> could never resolve, which is strictly worse than returning none.
/// </param>
/// <param name="NotReversibleReason">
/// Non-null when there is nothing to undo, or when the change landed on disk but its undo record did not. Callers should
/// surface this in place of the usual "call UndoChange" note. In the second case the server also trips its
/// unrecoverable breaker, so no further mutation is accepted this session.
/// </param>
/// <param name="LineChanges">
/// Per-file lines added/removed (from the text diff of pre-image vs written content), populated for
/// dry runs and applies. A tiny edit reporting hundreds of changed lines
/// is the visible signature of a whole-file reformat.
/// </param>
/// <param name="OtherData">
/// Non-fatal observations from the write chokepoint, copied from <c>ApplyChangesResult.OtherData</c> on an apply. Null on a dry run and when there are none. The one exception is an evaluation-only near-miss correction (<see cref="NearMissCorrection"/>): its findings are added after the apply's own, and are also present on a dry run that would have been corrected.
/// </param>
/// <param name="ReloadPending">
/// True on an apply that wrote a structural file (project, props, targets), so a full workspace reload was started in the
/// background: the workspace reports Loading until it ends and the next read waits for it. False on a dry run and for an ordinary source edit.
/// </param>
public record ApplyOutcome(
    string? ChangeId,
    bool DryRun,
    string? Diff = null,
    string? NotReversibleReason = null,
    List<FileLineChange>? LineChanges = null,
    List<OtherDataItem>? OtherData = null,
    bool ReloadPending = false
) : IOperationSuccess;
