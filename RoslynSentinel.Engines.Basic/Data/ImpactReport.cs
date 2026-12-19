using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic.Data;

public record ImpactReport(
    string SymbolName,
    string SymbolKind,
    List<ReferenceInfo> References,
    int TotalCallSites,
    int AffectedProjectsCount,
    // TODO: Error and ErrorCode are no longer set (AnalyzeImpactAsync throws NotFoundException); remove them once ResultStatusTests stops pinning the shared result shape.
    string? Error = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorCode = null,
    List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => ErrorCode ?? (IsError ? FailureCode.Exception : null);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}
