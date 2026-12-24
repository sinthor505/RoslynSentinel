using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

public record ImpactReport(
    string SymbolName,
    string SymbolKind,
    List<ReferenceInfo> References,
    int TotalCallSites,
    int AffectedProjectsCount,
    List<OtherDataItem>? OtherData = null
) : IOperationSuccess, IOtherDataResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
