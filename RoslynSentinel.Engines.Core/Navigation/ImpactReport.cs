using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Core.Navigation;

public record ImpactReport(
    string SymbolName,
    string SymbolKind,
    List<ReferenceInfo> References,
    int TotalCallSites,
    int AffectedProjectsCount,
    List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    // A returned report describes an operation that ran; a failure throws.
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => null;
}
