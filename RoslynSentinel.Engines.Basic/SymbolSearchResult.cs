using System.Text.Json.Serialization;

using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Success data of a symbol location lookup (LocateSymbol and <c>Search(mode: symbol)</c>).</summary>
public sealed record SymbolSearchResult(
    [property: ResultRecords] IReadOnlyList<SymbolLocation> Matches,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
