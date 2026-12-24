using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.Docs;

public class DocWriteResult : IOperationResult, IHasFacts
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; set; } = [];

    public bool IsError
    {
        get; set;
    }
    public string Filename { get; set; } = "";
    public string FullPath { get; set; } = "";
    public int BytesWritten
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? FailureCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode
    {
        get; set;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}
