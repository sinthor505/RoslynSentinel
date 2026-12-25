using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Snippets;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// EVALUATION data (see <see cref="NearMissOptions"/>): the outcome of a near-miss correction that
/// <see cref="NearMissAutoCorrector.TryAutoCorrectAsync"/> tried to write. It was either applied (<see cref="ApplyResult"/> set) or the write of
/// the corrected change set was refused (<see cref="Refusal"/> set, nothing written). When applied, the caller uses <see cref="ApplyResult"/> where it
/// used its own apply result, and <see cref="NearMissCorrection.CorrectedChanges"/> where it used its proposed change set (for
/// <c>ForgetFileMemories</c>, diffs, blob writes). When refused, the caller builds its normal rejection and puts <see cref="RefusalNotes"/> on it.
/// </summary>
/// <param name="ApplyResult">The workspace manager's result for the corrected change set, never an error; null when the write was refused.</param>
/// <param name="Correction">The correction: corrected text per file, spans, substitutions and findings.</param>
/// <param name="Refusal">Why the write of the corrected change set was refused; null when it was applied.</param>
public sealed record NearMissAutoCorrectResult(ApplyChangesResult? ApplyResult, NearMissCorrection Correction, IWriteFailure? Refusal = null)
{
    /// <summary>The corrected change set (the same files as the proposed change set).</summary>
    public Dictionary<FilePathWrapper, string> CorrectedChanges => Correction.CorrectedChanges;

    /// <summary>One finding per replaced name, for the success result (worded by <see cref="NearMissOptions.NameDisplay"/>).</summary>
    public IReadOnlyList<OtherDataItem> Findings => Correction.Findings;

    /// <summary>The note for the caller's rejection that a correction was tried and refused, with the refusal's code and summary; null when it was applied.</summary>
    public IReadOnlyList<OtherDataItem>? RefusalNotes => Refusal is null
        ? null
        : [new OtherDataItem(OtherDataItem.Sources.NearMissAutoCorrect, $"A near-miss auto-correction of this change was tried, and writing the corrected text was refused ({Refusal.ErrorCode}): {Refusal.Failure.Summary} Nothing from the correction was written; this rejection is for the text as you sent it.")];
}

/// <summary>
/// EVALUATION feature (see <see cref="NearMissOptions"/>): the shared auto-correct step for the sites that write through
/// <see cref="IWorkspaceMutator.ApplyProposedChangesAsync"/> directly instead of <c>ValidateAndApplyHelper</c> (ReplaceSnippet, WriteFile, ApplyDiff,
/// ApplyUnifiedDiff). Static and stateless, no MCP types.
/// </summary>
public static class NearMissAutoCorrector
{
    /// <summary>
    /// For a proposed change set the compile gate rejected: when <see cref="NearMissOptions.AutoCorrect"/> is on and the report has a
    /// CS0117, CS1061 or CS0103 error, detects the near-miss names, builds the strict-rule correction
    /// (<see cref="NearMissDetector.BuildCorrection"/>), checks that the correction spans explain every difference from the proposed text
    /// (<see cref="NearMissCorrection.SpansExplainCorrectedText"/>, the check <c>ValidateAndApplyHelper</c> uses) and writes the corrected change set through
    /// <c>ApplyProposedChangesAsync(validateChanges: true)</c>, which compile-validates it first and writes nothing when it fails.
    /// Returns the applied correction; a refused one (<see cref="NearMissAutoCorrectResult.Refusal"/>) when the corrected apply changed nothing and threw
    /// <see cref="WriteRejectedException"/>; or null (not applicable) when the option is off (no solution access, no detector call), the report has no such
    /// error or no rule holds. Whenever near-miss items were detected and nothing was applied, each item is recorded once through
    /// <see cref="NearMissDetector.RecordAmbiguous"/>; the caller then builds the normal rejection from its ORIGINAL apply result.
    /// Substitutions are recorded through <see cref="NearMissRecorder"/> only after the write succeeded. A detector, builder or recorder failure
    /// (anything but cancellation) never breaks the rejection or the success it decorates. A <see cref="PartialWriteException"/> of the corrected apply
    /// propagates: files were changed, so the caller's rejection would be wrong.
    /// </summary>
    /// <param name="workspaceManager">Supplies the committed solution for detection and applies the corrected change set.</param>
    /// <param name="proposedChanges">The change set the compile gate rejected (the caller's own text per file). Not modified.</param>
    /// <param name="rejectedReport">The compile gate's diagnostics for <paramref name="proposedChanges"/> (<c>ApplyChangesResult.ValidationResult</c>).</param>
    /// <param name="toolName">The tool name written into each recorded substitution.</param>
    /// <param name="staleReadPolicy">The policy the caller's own apply passed; the corrected apply uses the same one.</param>
    public static async Task<NearMissAutoCorrectResult?> TryAutoCorrectAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> proposedChanges,
        DiagnosticReport rejectedReport,
        string toolName,
        StaleReadPolicy staleReadPolicy,
        CancellationToken cancellationToken = default)
    {
        // TODO: ambiguous near-miss hints are recorded (NearMissDetector.RecordAmbiguous) only with AutoCorrect on; record them for the hide-only arm too if the eval needs them, and CreateFile/WriteFile to a new path get no near-miss items (not baseline documents)
        if (!NearMissOptions.AutoCorrect || !rejectedReport.Diagnostics.Any(d => d.Severity == "Error" && d.Id is "CS0117" or "CS1061" or "CS0103"))
        {
            return null;
        }

        IReadOnlyList<NearMissName>? nearMisses = null;
        NearMissAutoCorrectResult? refused = null;
        try
        {
            nearMisses = await EditImpactGate.DetectNearMissesAsync(workspaceManager, proposedChanges, rejectedReport.Diagnostics, cancellationToken);
            if (nearMisses is not { Count: > 0 })
            {
                return null;
            }

            var correction = NearMissDetector.BuildCorrection(proposedChanges, rejectedReport.Diagnostics, nearMisses, toolName);
            if (correction is not null && correction.SpansExplainCorrectedText(proposedChanges))
            {
                ApplyChangesResult? applied = null;
                try
                {
                    applied = await workspaceManager.ApplyProposedChangesAsync(
                        correction.CorrectedChanges, validateChanges: true, rollbackOnPartialFailure: true, cancellationToken: cancellationToken, staleReadPolicy: staleReadPolicy);
                }
                // Only a write that changed nothing; a PartialWriteException leaves this method.
                catch (WriteRejectedException ex)
                {
                    refused = new NearMissAutoCorrectResult(null, correction, ex);
                }

                if (applied is not null)
                {
                    try
                    {
                        foreach (var substitution in correction.Substitutions)
                        {
                            NearMissRecorder.Record(substitution);
                        }
                    }
                    // The write stands: a recorder failure must not turn it into a rejection.
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                    }

                    return new NearMissAutoCorrectResult(applied, correction);
                }
            }
        }
        // The correction is an optional extra on a rejection that is about to be reported: a failure of it must not replace that rejection.
        // A partial write is not such a failure: files were changed, and its exception must reach the caller.
        catch (Exception ex) when (ex is not OperationCanceledException and not PartialWriteException)
        {
        }

        if (nearMisses is { Count: > 0 })
        {
            try
            {
                NearMissDetector.RecordAmbiguous(proposedChanges, nearMisses, toolName);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        return refused;
    }
}
