using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Result of a write that landed: every requested change was applied or was already on disk. A refused,
/// compile-rejected, failed or partial write throws an <see cref="IWriteFailure"/> exception instead.
/// <para><see cref="WorkspaceInSync"/> indicates whether the in-memory workspace was
/// successfully refreshed after the write. If <c>false</c>, call <c>load_solution</c>
/// to resync before making further semantic queries.</para>
/// <para><see cref="PreImages"/> maps each file path to its content immediately before
/// the write (null if the file did not exist). Callers use this to populate
/// <c>OperationItemRecord.BeforeSource</c> in forensic blobs, enabling undo.</para>
/// <para><see cref="PostImages"/> maps each file the chokepoint actually wrote to disk to the exact text it wrote
/// (after the EOL pre-pass, so it can differ from the proposed text). No-op writes and deleted files have no entry.
/// In-process only: never serialised to tool output, so callers read it when building operation blobs
/// (<c>OperationItemRecord.AfterSource</c>).</para>
/// <para><see cref="CreatedFiles"/> lists files the chokepoint created on this call: no file existed before, the pre-image
/// read did not fail, and the write landed. Empty when none. Keys match <see cref="SucceededFiles"/> entries.</para>
/// <para><see cref="ChangeId"/> is the id of the operation blob written for this apply, shown on the tool response so a
/// caller can pass it to UndoChange; null when no blob was written.</para>
/// <para><see cref="NoOpFiles"/> lists files whose proposed content was skipped rather than re-written -> either
/// byte-for-byte identical to what was already on disk, or (for .cs files) semantically identical after whitespace
/// normalization. The write still succeeded: the file on disk already matches what the caller proposed, so skipping the
/// physical write avoids no-op churn/watcher noise without changing the outcome. <see cref="Summary"/> reports this as a
/// success, to avoid misleading callers into thinking their change didn't take effect. Files the chokepoint skipped are
/// also in <see cref="SucceededFiles"/>; the files of a repeated (already applied) edit are only in
/// <see cref="NoOpFiles"/>.</para>
/// <para><see cref="OtherData"/> carries non-fatal observations from the write chokepoint (for example a
/// pre-image that was written outside the chokepoint with the wrong line endings). Null when there are none.</para>
/// <para><see cref="NeedsFullReload"/> is <c>true</c> when a structural file in the write set (project, props, targets) queued a
/// full workspace reload instead of the per-document fold; <see cref="WorkspaceInSync"/> is then <c>false</c> until the reload
/// lands. Omitted from the wire when <c>false</c>.</para>
/// </summary>
public record ApplyChangesResult(
    List<string> SucceededFiles,
    string Summary,
    bool WorkspaceInSync = false,
    [property: System.Text.Json.Serialization.JsonIgnore] int WorkspaceVersion = 0,
    IReadOnlyDictionary<string, string?>? PreImages = null,
    DiagnosticReport? ValidationResult = null,
    List<string>? NoOpFiles = null,
    List<OtherDataItem>? OtherData = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool NeedsFullReload = false,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyDictionary<string, string?>? PostImages = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? CreatedFiles = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ChangeId = null
) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    /// <summary>Always false: a failed write throws.</summary>
    // TODO: remove with the move to IOperationSuccess; the CS0618 warnings list the dead reads left.
    [Obsolete("A returned write result means success")]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => false;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    /// <summary>
    /// The <see cref="Summary"/> text of a write, built by the write chokepoint so the wording
    /// lives in one place; a failed write's exception carries the same text. <paramref name="rolledBackCount"/> above zero
    /// gives the partial-failure text; otherwise the normal text. File names (not paths) are expected in
    /// <paramref name="failedFileNames"/> and <paramref name="noOpFileNames"/>.
    /// </summary>
    public static string BuildSummary(int succeededCount, int deleteCount, int failedCount, int rolledBackCount, IEnumerable<string> failedFileNames, IReadOnlyCollection<string> noOpFileNames, int notRestoredCount = 0)
    {
        var summary = notRestoredCount > 0
            ? $"Partial write failure - {rolledBackCount} already-written/deleted file(s) rolled back, {notRestoredCount} could not be restored and stay changed. {failedCount} file(s) failed: {string.Join(", ", failedFileNames)}."
            : rolledBackCount > 0
            ? $"Partial write failure - {rolledBackCount} already-written/deleted file(s) rolled back to keep the change atomic. {failedCount} file(s) failed: {string.Join(", ", failedFileNames)}."
            : $"Applied changes to {succeededCount} file(s) successfully ({deleteCount} delete(s)). {failedCount} failures.";
        if (noOpFileNames.Count > 0)
        {
            summary += $" The operation was successful. The old and new content of {noOpFileNames.Count} file(s) were semantically identical: {string.Join(", ", noOpFileNames)}.";
        }

        return summary;
    }

    /// <summary>
    /// The exact text the chokepoint wrote for <paramref name="filePath"/> (<see cref="PostImages"/>); null when nothing was
    /// written for it (no-op write, delete). Self-building blob sites use it for
    /// <c>OperationItemRecord.AfterSource</c>, never the proposed or attempted text.
    /// </summary>
    public string? WrittenTextFor(string filePath)
    {
        string? written = null;
        PostImages?.TryGetValue(filePath, out written);
        return written;
    }
}
