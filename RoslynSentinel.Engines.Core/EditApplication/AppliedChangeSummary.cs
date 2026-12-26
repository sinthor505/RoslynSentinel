using System.Text.Json.Serialization;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Result summary returned by the write-through refactoring tools (ValidateAndApplyAsync).
/// The change is already written to disk (or, when <see cref="DryRun"/> is true, validated
/// but deliberately not written) -> there is no separate apply step.
/// </summary>
/// <remarks>
/// Build it with <see cref="From(ApplyOutcome, List{FilePathWrapper}, string, DocumentChangeSet?, bool, int?, List{AppliedEditSpan}?)"/>
/// (or the preview-only overload) so no site forgets <see cref="LineChanges"/> or <see cref="OtherData"/>. The primary constructor is
/// deliberately not [Obsolete]: tests construct it directly and positional deconstruction relies on it, so
/// <c>From</c> is the convention for tool code rather than a compiler-enforced rule.
/// </remarks>
public record AppliedChangeSummary(
    string? ChangeId,
    List<FilePathWrapper> AffectedFiles,
    string Description,
    bool DryRun,
    string? Diff = null,
    [property: JsonIgnore] int? WorkspaceVersion = null,
        DocumentChangeSet? ChangedContent = null,
    bool Validated = false,
    List<FileLineChange>? LineChanges = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<AppliedEditSpan>? EditSpans = null,
    List<OtherDataItem>? OtherData = null
) : IOperationSuccess, IOtherDataResult
{
    /// <summary>Write-chokepoint items copied from <c>ApplyOutcome.OtherData</c>. Null, and so omitted, when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    /// <summary>Constructor parameters left unread because a move's cleanup removed the field they fed, as "Ctor(types): name". Null, and so omitted, when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? UnusedConstructorParameters { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>
    /// Machine-parseable outcome -> "dry_run_ok" when validated but deliberately not written,
    /// "not_written" when autoStage=false (tool only proposed contents, did not write),
    /// "no_changes" when the operation produced nothing to write, otherwise "applied".
    /// </summary>
    /// <remarks>
    /// "no_changes" exists because this used to report "applied" for an empty change set, which
    /// told the agent its edit had landed when no file had been touched. Reachable when an operation
    /// finds nothing to change and returns an empty dictionary rather than an error.
    /// "not_written" is reported when the tool only proposed file contents (autoStage=false) and wrote nothing to disk.
    /// </remarks>
    public string Status => DryRun
        ? "dry_run_ok"
        : NotWritten ? "not_written" : AffectedFiles.Count == 0 ? "no_changes" : "applied";

    /// <summary>
    /// Builds the summary of a validate-then-apply call from its <see cref="ApplyOutcome"/>: ChangeId, DryRun, Diff, LineChanges and OtherData are
    /// copied from <paramref name="apply"/>, so a site cannot forget the last two. <paramref name="validated"/> defaults to true (the outcome
    /// went through the compile gate); pass the files' new text as <paramref name="changedContent"/> when the tool echoes it.
    /// A site that drops the diff unless the caller asked for it uses <c>From(...) with { Diff = ... }</c>.
    /// </summary>
    public static AppliedChangeSummary From(
        ApplyOutcome apply,
        List<FilePathWrapper> affectedFiles,
        string description,
        DocumentChangeSet? changedContent = null,
        bool validated = true,
        int? workspaceVersion = null,
        List<AppliedEditSpan>? editSpans = null,
        bool returnDiffDeclared = true)
        => new(
            apply.ChangeId,
            affectedFiles,
            description,
            apply.DryRun,
            apply.Diff,
            workspaceVersion,
            changedContent,
            validated,
            apply.LineChanges,
            editSpans,
            apply.OtherData)
        {
            ReturnDiffDeclared = returnDiffDeclared
        };

    /// <summary>
    /// Builds the summary of a preview-only result that has no <see cref="ApplyOutcome"/> (autoStage=false: proposed contents, nothing written,
    /// <see cref="ChangeId"/> null). Pass <paramref name="lineChanges"/> from <c>ValidateAndApplyHelper.ComputeLineChangesAsync</c>;
    /// null/empty is right for a no-op with no affected files. <paramref name="validated"/> defaults to false (nothing went through the compile gate).
    /// </summary>
    public static AppliedChangeSummary From(
        List<FileLineChange>? lineChanges,
        List<OtherDataItem>? findings,
        List<FilePathWrapper> affectedFiles,
        string description,
        bool dryRun = false,
        string? diff = null,
        DocumentChangeSet? changedContent = null,
        bool validated = false,
        bool returnDiffDeclared = true)
        => new(
            null,
            affectedFiles,
            description,
            dryRun,
            diff,
            null,
            changedContent,
            validated,
            lineChanges,
            null,
            findings)
        {
            ReturnDiffDeclared = returnDiffDeclared
        };

    /// <summary>
    /// true when no-stage result (autoStage=false): proposed contents only, nothing written to disk.
    /// Indicated by !DryRun, !Validated, ChangedContent present, ChangeId null.
    /// </summary>
    private bool NotWritten => !DryRun && !Validated && ChangedContent != null && ChangeId == null;

    /// <summary>
    /// Inline only for no-stage results (Validated false) and when ChangedContentOptions.InlineOnApply is on; otherwise null.
    /// A dry run is compact too: lineChanges say what would change and the diff (returnDiff: true) shows it, never the whole file.
    /// A real apply stays null: its updated text is the stored successData.changedFiles payload (largeResult.resultId).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DocumentChangeSet? ChangedContent { get; init; } = (DryRun || Validated) && !ChangedContentOptions.InlineOnApply ? null : ChangedContent;

    /// <summary>
    /// false when the producing tool does not declare a returnDiff parameter: <see cref="Facts"/> then omits the returnDiff retry. Defaults to true. Not serialized.
    /// </summary>
    [JsonIgnore]
    public bool ReturnDiffDeclared { get; init; } = true;

    /// <summary>
    /// Batch edits that changed nothing in an otherwise successful batch (their Index is the batchEdits position).
    /// Null when every edit applied.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BatchEditFailure>? NoEffectEdits
    {
        get; init;
    }

    /// <summary>Facts a producer adds beside the ones derived from this summary; listed first in <see cref="Facts"/>. Not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> ExtraFacts { get; init; } = [];

    /// <summary>The next steps this result supports: <see cref="ExtraFacts"/>, then the ones its state implies. Not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts
    {
        get
        {
            var facts = new List<IEngineHint>(ExtraFacts);
            // A dry run with no affected files has nothing to apply or to diff, so neither retry would do anything.
            if (DryRun && AffectedFiles.Count > 0)
            {
                facts.Add(RetryWith("dryRun", "false"));

                // A producer whose caller has no returnDiff input passes returnDiffDeclared: false, so no retry names an input it rejects.
                if (ReturnDiffDeclared && ChangedContent == null && string.IsNullOrEmpty(Diff))
                {
                    facts.Add(RetryWith("returnDiff", "true"));
                }
            }

            if (NotWritten)
            {
                facts.Add(RetryWith("autoStage", "true"));
            }

            if (!DryRun && !string.IsNullOrEmpty(ChangeId))
            {
                facts.Add(new UndoChangeHint(ChangeId));
            }

            // Several written files are named by affectedFiles; one read call is only useful for a single file.
            if (ContentNotEchoed && AffectedFiles.Count == 1)
            {
                facts.Add(new ReadTargetHint(AffectedFiles[0].ToString()));
            }

            return facts;
        }
    }

    private static RetryInputsHint RetryWith(string input, string value) => new(new Dictionary<string, string> { [input] = value }, []);

    public string Note
    {
        get
        {
            if (DryRun)
            {
                var preview = ChangedContent != null
                    ? "The proposed file contents are in changedContent."
                    : !string.IsNullOrEmpty(Diff)
                        ? "The diff is the preview."
                        : "Compact preview: lineChanges lists the per-file changes.";
                return $"Validated - introduces no new compiler errors. Not written to disk (dryRun=true). {preview}";
            }

            if (NotWritten)
            {
                return "Nothing was written (autoStage=false). The proposed file contents are in changedContent; apply them yourself.";
            }

            // No ChangeId on a non-dry-run means no undo record exists -> either because nothing was
            // written (a no-op) or because the blob write failed. Either way, offering an undo here
            // would be a lie, and used to be one: run 20260910-013550-398 returned an undo offer with
            // a changeId that could never be resolved. The two cases are distinguished by
            // AffectedFiles, and the specific reason travels in ApplyOutcome.NotReversibleReason for
            // callers that surface it.
            if (!string.IsNullOrEmpty(ChangeId))
            {
                return "Written to disk." + NotEchoedNote();
            }

            return AffectedFiles.Count == 0
                ? "No changes were produced, so nothing was written and there is nothing to undo. If you expected a change, the operation matched no target."
                : "Written to disk, but NOT reversible: the server could not record an undo entry for this change. Revert manually (e.g. via version control) if needed." + NotEchoedNote();
        }
    }

    /// <summary>true when the write happened but the response does not carry the new text.</summary>
    private bool ContentNotEchoed => !DryRun && !NotWritten && ChangedContent == null && (Validated || ContentStored);

    /// <summary>The real apply recorded its written files (ValidateAndApplyHelper.RecordChangedFiles), so they are stored with the response. False without a ToolCallContext.</summary>
    private static bool ContentStored => OperationContext.Current?.ChangedFiles.Count > 0;

    private string NotEchoedNote()
    {
        if (!ContentNotEchoed)
        {
            return "";
        }

        var stored = ContentStored ? "; it is stored with this response (see largeResult)" : "";
        var ranges = LineChanges?.Any(change => change.ChangedRanges is { Count: > 0 }) == true
            ? " The changed lines are in lineChanges[].changedRanges."
            : "";
        return $" The updated content is not echoed{stored}.{ranges}";
    }
}
