using System.Text.Json.Serialization;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Success data of a type member listing (GetTypeInfo members).</summary>
public sealed record TypeMembersResult(
    [property: ResultRecords] IReadOnlyList<TypeMemberDetail> Members,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
{
    /// <summary>The automatic type pick the listing made; null when there was none.</summary>
    [JsonIgnore]
    public RoslynSentinel.Common.Resolution.SelectionFact? Selection { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
