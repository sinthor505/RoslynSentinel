using System.Text.Json.Serialization;

using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Success data of a type member listing (GetTypeInfo members).</summary>
public sealed record TypeMembersResult(
    [property: ResultRecords] IReadOnlyList<TypeMemberDetail> Members,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
