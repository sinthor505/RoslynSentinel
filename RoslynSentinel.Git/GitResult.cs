using System.Text.Json.Serialization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Git;

public record GitResult : IOperationResult, IOtherDataResult
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData
    {
        get; init;
    }

    // `with` clones the runtime type, so a subclass result stays its subclass.
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    // Not serialized: the tool boundary reports success or failure on the envelope's isError, and a failed result
    // is replaced by ErrorData, so the copy inside successData was always false.
    [JsonIgnore]
    public bool IsError
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }

    /// <summary>Canonical status: Success when not an error, otherwise <see cref="GitErrorCodes.ToResultStatus"/> of <see cref="Code"/>.</summary>
    ResultStatus IOperationResult.Status => IsError ? GitErrorCodes.ToResultStatus(Code) : ResultStatus.Success;

    /// <summary>The code the GitTool tool reports on failure: <see cref="ErrorKind"/>, or the fallback GitError. Null on success.</summary>
    [JsonIgnore]
    public string? Code => IsError ? ErrorKind ?? GitErrorCodes.Fallback : null;

    /// <summary>Machine-readable cause of a failure, one of <see cref="GitErrorCodes"/>, when the cause is
    /// known. Null means unclassified: the GitTool tool then reports the fallback code GitError. Never
    /// serialized with a success payload.</summary>
    [JsonIgnore]
    public string? ErrorKind
    {
        get; set;
    }

    /// <summary>Short actionable next step for a classified failure (which call would work). Null when
    /// the failure is unclassified.</summary>
    [JsonIgnore]
    public string? ErrorDetail
    {
        get; set;
    }

    /// <summary>Typed facts the engine reported; a renderer turns them into next-call hints. Never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; set; } = [];
}
