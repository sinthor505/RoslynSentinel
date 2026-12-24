using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Everything a failed write holds. The members mirror <see cref="ApplyChangesResult"/>; file lists and images are
/// in process only.
/// </summary>
/// <param name="Summary">The write's own summary of the failure, without an operation label.</param>
/// <param name="FailedFiles">Each file that was not written, with its reason.</param>
/// <param name="Diagnostics">The compile gate's report; set only for a compile rejection.</param>
/// <param name="RefusalReport">Any other report the failed result held: a refusal's (the foreign-write refusal) or the
/// passing one on a disk failure.</param>
public record WriteFailure(
    string Summary,
    Dictionary<FilePathWrapper, string> FailedFiles,
    string? RefusalCode = null,
    IReadOnlyList<string>? SucceededFiles = null,
    IReadOnlyList<string>? NoOpFiles = null,
    IReadOnlyList<string>? RolledBackFiles = null,
    IReadOnlyList<string>? RollbackFailedFiles = null,
    DiagnosticReport? Diagnostics = null,
    IReadOnlyDictionary<string, string?>? PreImages = null,
    IReadOnlyDictionary<string, string?>? PostImages = null,
    IReadOnlyList<string>? CreatedFiles = null,
    List<OtherDataItem>? OtherData = null,
    bool WorkspaceInSync = false,
    bool NeedsFullReload = false,
    int WorkspaceVersion = 0,
    DiagnosticReport? RefusalReport = null) : IHasFacts
{
    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>The failure a failed apply result describes; every member of the result that a failure can hold is carried.</summary>
    public static WriteFailure From(ApplyChangesResult result) =>
        new(
            result.Summary,
            result.FailedFiles,
            RefusalCode: result.RefusalCode,
            SucceededFiles: result.SucceededFiles,
            NoOpFiles: result.NoOpFiles,
            RolledBackFiles: result.RolledBackFiles,
            RollbackFailedFiles: result.RollbackFailedFiles,
            Diagnostics: result.IsCompileRejection ? result.ValidationResult : null,
            PreImages: result.PreImages,
            PostImages: result.PostImages,
            CreatedFiles: result.CreatedFiles,
            OtherData: result.OtherData,
            WorkspaceInSync: result.WorkspaceInSync,
            NeedsFullReload: result.NeedsFullReload,
            WorkspaceVersion: result.WorkspaceVersion,
            RefusalReport: result.IsCompileRejection ? null : result.ValidationResult)
        {
            Facts = result.Facts
        };
}

/// <summary>What the exceptions of a failed write share: the code and the <see cref="WriteFailure"/>.</summary>
public interface IWriteFailure
{
    /// <summary>The stable error code naming the failure cause.</summary>
    string ErrorCode
    {
        get;
    }

    /// <summary>What the failed write left behind.</summary>
    WriteFailure Failure
    {
        get;
    }

    /// <summary>
    /// A copy of the same exception type with <paramref name="messagePrefix"/> in front of the message and
    /// <paramref name="addOtherData"/> appended to its findings. <see cref="Failure"/> is kept as it is.
    /// </summary>
    Exception With(string? messagePrefix = null, IReadOnlyList<OtherDataItem>? addOtherData = null);
}
/// <summary>A write that changed nothing: a guard refusal, a compile rejection, or a failed or fully rolled back write.</summary>
public sealed class WriteRejectedException : EditRefusedException, IWriteFailure
{
    public WriteRejectedException(ResultError error, WriteFailure failure) : base(error.ErrorCode, error.Message)
    {
        Detail = error.Detail;
        StructuredDetail = error.StructuredDetail;
        OtherData = error.OtherData;
        Facts = error.Facts;
        Failure = failure;
    }

    public WriteFailure Failure
    {
        get;
    }

    // Declared here because this type holds a Failure that declares Facts; the value is the family's.
    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public new IReadOnlyList<IEngineHint> Facts
    {
        get => base.Facts;
        init => base.Facts = value;
    }

    public Exception With(string? messagePrefix = null, IReadOnlyList<OtherDataItem>? addOtherData = null)
    {
        var error = new ResultError(ErrorCode, messagePrefix + Message, Detail, StructuredDetail)
        {
            OtherData = [.. OtherData ?? [], .. addOtherData ?? []],
            Facts = Facts
        };
        var copy = new WriteRejectedException(error, Failure);
        foreach (var row in AttachedDetail)
        {
            copy.AttachDetail(row);
        }

        return copy;
    }
}
/// <summary>A failed write that left files changed: some were written and kept, or a rollback could not restore them.</summary>
public sealed class PartialWriteException : SentinelException, IWriteFailure
{
    private readonly string _errorCode;

    public PartialWriteException(ResultError error, WriteFailure failure) : base(error.Message)
    {
        _errorCode = error.ErrorCode;
        Detail = error.Detail;
        StructuredDetail = error.StructuredDetail;
        OtherData = error.OtherData;
        Facts = error.Facts;
        Failure = failure;
        Files = WriteRefusal.FilesOf(failure);
    }

    public override string ErrorCode => _errorCode;

    public WriteFailure Failure
    {
        get;
    }

    /// <summary>The state each file is left in; no-op files are not listed.</summary>
    public IReadOnlyList<WriteFailureFile> Files
    {
        get;
    }

    /// <summary>Caller-facing text for <c>errorData.detail</c>; null when there is none.</summary>
    public string? Detail
    {
        get; init;
    }

    public override string? ErrorDataDetail => Detail;

    /// <summary>Non-fatal observations for <c>errorData.otherData</c>; null when there are none.</summary>
    public IReadOnlyList<OtherDataItem>? OtherData
    {
        get; init;
    }

    // Declared here because this type holds a Failure that declares Facts; the value is the family's.
    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public new IReadOnlyList<IEngineHint> Facts
    {
        get => base.Facts;
        init => base.Facts = value;
    }

    public Exception With(string? messagePrefix = null, IReadOnlyList<OtherDataItem>? addOtherData = null)
    {
        var error = new ResultError(ErrorCode, messagePrefix + Message, Detail, StructuredDetail)
        {
            OtherData = [.. OtherData ?? [], .. addOtherData ?? []],
            Facts = Facts
        };
        var copy = new PartialWriteException(error, Failure);
        foreach (var row in AttachedDetail)
        {
            copy.AttachDetail(row);
        }

        return copy;
    }
}
/// <summary>Builds and throws the exception of a failed write.</summary>
public static class WriteFailureExceptions
{
    /// <summary>The operation label of a write whose caller gave none.</summary>
    private const string DefaultLabel = "Write";

    /// <summary>
    /// The exception for <paramref name="failure"/>: <see cref="PartialWriteException"/> when files stay changed, else
    /// <see cref="WriteRejectedException"/>. Both are <see cref="IWriteFailure"/>. Message, code, structured detail and facts
    /// are those of <see cref="WriteRefusal"/>; a compile rejection is <see cref="FailureCode.ValidationFailed"/>.
    /// </summary>
    public static SentinelException Create(WriteFailure failure, string? operationLabel, EditAttributionLedger? ledger)
    {
        var label = operationLabel ?? DefaultLabel;
        var mapped = failure.Diagnostics is not null
            ? new ResultError(FailureCode.ValidationFailed, $"{label}: {failure.Summary}") { Facts = failure.Facts }
            : WriteRefusal.Map(label, failure, ledger);
        var error = mapped with { OtherData = failure.OtherData };

        return From(error, failure);
    }

    /// <summary>The exception for a failed write whose <paramref name="error"/> and <paramref name="failure"/> are already built.</summary>
    public static SentinelException From(ResultError error, WriteFailure failure) =>
        IsPartial(failure)
            ? new PartialWriteException(error, failure)
            : new WriteRejectedException(error, failure);

    /// <summary>Throws the exception of <see cref="Create"/> for a failed <paramref name="result"/>; does nothing on success.</summary>
    public static void ThrowIfFailed(ApplyChangesResult result, string? operationLabel, EditAttributionLedger? ledger)
    {
        if (result.IsError)
        {
            throw Create(WriteFailure.From(result), operationLabel, ledger);
        }
    }

    /// <summary>The text of a partial write: the files written (no-ops apart) and the files that could not be restored.</summary>
    public static string DescribePartialWrite(string subject, WriteFailure failure)
    {
        var noOp = failure.NoOpFiles ?? [];
        var written = (failure.SucceededFiles ?? []).Where(p => !noOp.Contains(p)).ToList();
        var notRestored = failure.RollbackFailedFiles ?? [];
        var parts = new List<string>();
        if (written.Count > 0)
        {
            parts.Add($"written: {string.Join(", ", written)}");
        }

        if (notRestored.Count > 0)
        {
            parts.Add($"could not be restored: {string.Join(", ", notRestored)}");
        }

        return $"{subject}: the write was partial ({string.Join("; ", parts)}).";
    }

    // A rollback clears SucceededFiles, so what is left there (no-ops apart) or could not be restored stays changed.
    private static bool IsPartial(WriteFailure failure)
    {
        var noOp = failure.NoOpFiles ?? [];
        return (failure.SucceededFiles ?? []).Any(p => !noOp.Contains(p))
            || failure.RollbackFailedFiles is { Count: > 0 };
    }
}
