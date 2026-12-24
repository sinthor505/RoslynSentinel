using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Result of an attempt to apply multiple file changes to disk.
/// <para><see cref="WorkspaceInSync"/> indicates whether the in-memory workspace was
/// successfully refreshed after the write. If <c>false</c>, call <c>load_solution</c>
/// to resync before making further semantic queries.</para>
/// <para><see cref="PreImages"/> maps each file path to its content immediately before
/// the write (null if the file did not exist). Callers use this to populate
/// <see cref="OperationItemRecord.BeforeSource"/> in forensic blobs, enabling undo.</para>
/// <para><see cref="PostImages"/> maps each file the chokepoint actually wrote to disk to the exact text it wrote
/// (after the EOL pre-pass, so it can differ from the proposed text). No-op writes, deleted files and files rolled back
/// after a partial failure have no entry. Null on refusals. In-process only: never serialised to tool output, so
/// callers read it when building operation blobs (<see cref="OperationItemRecord.AfterSource"/>).</para>
/// <para><see cref="CreatedFiles"/> lists files the chokepoint created on this call: no file existed before, the pre-image read did not fail, and the write landed. Null on refusals, empty when none. Keys match <see cref="SucceededFiles"/> entries.</para>
/// <para><see cref="ChangeId"/> is the id of the operation blob written for this apply, shown on the tool response so a caller can pass it to UndoChange; null when no blob was written or on refusals.</para>
/// <para><see cref="NoOpFiles"/> lists files included in <see cref="SucceededFiles"/> whose
/// proposed content was skipped rather than re-written -> either byte-for-byte identical to what
/// was already on disk, or (for .cs files) semantically identical after whitespace
/// normalization. The write still succeeded: the file on disk already matches what the caller
/// proposed, so skipping the physical write avoids no-op churn/watcher noise without changing
/// the outcome. <see cref="Summary"/> reports this the same way -> as a success, not a failure or
/// partial write -> to avoid misleading callers into thinking their change didn't take effect.</para>
/// <para><see cref="OtherData"/> carries non-fatal observations from the write chokepoint (for example a
/// pre-image that was written outside the chokepoint with the wrong line endings). Null when there are none.</para>
/// <para><see cref="NeedsFullReload"/> is <c>true</c> when a structural file in the write set (project, props, targets) queued a
/// full workspace reload instead of the per-document fold; <see cref="WorkspaceInSync"/> is then <c>false</c> until the reload
/// lands. Omitted from the wire when <c>false</c>.</para>
/// <para><see cref="RollbackFailedFiles"/> lists files changed by this call whose restore failed; no-op files are not listed. Null when none.</para>
/// </summary>
public record ApplyChangesResult(
    [property: System.Text.Json.Serialization.JsonIgnore] bool IsError,
    List<string> SucceededFiles,
    Dictionary<FilePathWrapper, string> FailedFiles,
    string Summary,
    bool WorkspaceInSync = false,
    [property: System.Text.Json.Serialization.JsonIgnore] int WorkspaceVersion = 0,
    IReadOnlyDictionary<string, string?>? PreImages = null,
    DiagnosticReport? ValidationResult = null,
    List<string>? RolledBackFiles = null,
    List<string>? NoOpFiles = null,
    string? RefusalCode = null,
    List<OtherDataItem>? OtherData = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool NeedsFullReload = false,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyDictionary<string, string?>? PostImages = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? CreatedFiles = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ChangeId = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? RollbackFailedFiles = null
) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    /// <summary>True when the compile gate rejected the change: IsError, no RefusalCode, and a ValidationResult with IsError set.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCompileRejection => IsError && RefusalCode is null && ValidationResult is { IsError: true };

    /// <summary>Failure code: <see cref="RefusalCode"/> when the write chokepoint refused, <see cref="FailureCode.ValidationFailed"/> when <see cref="IsCompileRejection"/> holds, else <see cref="FailureCode.WriteFailed"/> (the OS refused a write or delete). Null on success.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? RefusalCode ?? (IsCompileRejection ? FailureCode.ValidationFailed : FailureCode.WriteFailed) : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError ? Summary : null;

    /// <summary>
    /// The <see cref="Summary"/> text for an apply, shared by the real workspace manager and the test fake so the wording
    /// lives in one place. <paramref name="rolledBackCount"/> above zero gives the partial-failure text; otherwise the
    /// normal text. File names (not paths) are expected in <paramref name="failedFileNames"/> and <paramref name="noOpFileNames"/>.
    /// </summary>
    public static string BuildSummary(int succeededCount, int deleteCount, int failedCount, int rolledBackCount, IEnumerable<string> failedFileNames, IReadOnlyCollection<string> noOpFileNames)
    {
        var summary = rolledBackCount > 0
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
    /// written for it (refusal, no-op write, delete, rollback). Self-building blob sites use it for
    /// <see cref="OperationItemRecord.AfterSource"/>, never the proposed or attempted text.
    /// </summary>
    public string? WrittenTextFor(string filePath)
    {
        string? written = null;
        PostImages?.TryGetValue(filePath, out written);
        return written;
    }
}
