namespace RoslynSentinel.Common.Data;

public record ImpactReport(
    string SymbolName,
    string SymbolKind,
    List<ReferenceInfo> References,
    int TotalCallSites,
    int AffectedProjectsCount,
    string? Error = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorCode = null,
    [property: System.Text.Json.Serialization.JsonIgnore] List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => ErrorCode ?? (IsError ? ToolErrorCode.Exception : null);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}
