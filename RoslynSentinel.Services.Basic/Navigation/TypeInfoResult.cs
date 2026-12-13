using System.Text.Json.Serialization;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Data;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>Success data of GetTypeInfo with include=both: the hierarchy and the member list.</summary>
public sealed record TypeInfoResult(
    TypeHierarchyReport Hierarchy,
    [property: ResultRecords] IReadOnlyList<TypeMemberDetail> Members) : IOtherDataResult, ISelectionResult
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    [JsonIgnore]
    public SelectionFact? Selection { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
