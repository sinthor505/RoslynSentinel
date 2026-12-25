using System.Text.Json.Serialization;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Core.Navigation;

namespace RoslynSentinel.Services.Core.Data;

// Payload of ListAll and the Search declaration-kind modes. Summary is present only when the list was capped; it counts all matches.
public sealed record SymbolListResult(
    IReadOnlyList<SolutionSymbolEntry> Symbols,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ListSummary? Summary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the service reports for Rendering to turn into hints; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
