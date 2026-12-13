using System.Text.Json.Serialization;
using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Basic.Data;

// Payload of ListAll and the Search declaration-kind modes. Summary is present only when the list was capped; it counts all matches.
public sealed record SymbolListResult(
    IReadOnlyList<SolutionSymbolEntry> Symbols,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ListSummary? Summary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
