using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.Docs;

public class DocReadResult : IOperationResult, IHasFacts
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null || !Found;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => !Found && Error is null ? ResultStatus.NotFound : ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => !IsError ? null : (ErrorCode ?? (!Found && Error is null ? FailureCode.NotFound : FailureCode.Exception));

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode
    {
        get; set;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error ?? (Found ? null : "Document not found");

    public bool Found
    {
        get; set;
    }
    public string Filename { get; set; } = "";
    public string? Content
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }
    /// <summary>
    /// Set when basename fallback resolved the request to a path other than the one asked for.
    /// Without this the substitution is invisible: Found=true and only Filename differs, which
    /// once caused a whole agent run to execute the wrong plan (run 20260910-013550-398).
    /// </summary>
    public string? Warning
    {
        get; set;
    }
}
