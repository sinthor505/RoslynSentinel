using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Support;

public record MsAugmentResult([property: System.Text.Json.Serialization.JsonIgnore] bool IsError, string? Error, string? UpdatedContent, [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorCode = null) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => ErrorCode ?? (IsError ? FailureCode.Exception : null);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>
    /// Builds a failed result. The error code is required so every failure is classified:
    /// bad argument -> InvalidArgument, missing target -> NotFound, several matches -> Ambiguous,
    /// target cannot take the change -> TargetIneligible, internal fault -> Exception.
    /// </summary>
    public static MsAugmentResult Fail(string error, string errorCode) => new(true, error, null, errorCode);
    public static MsAugmentResult Ok(string content) => new(false, null, content);
}
