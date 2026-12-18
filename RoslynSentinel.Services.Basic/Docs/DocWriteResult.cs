using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Basic.Docs;

public class DocWriteResult : IOperationResult
{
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
