using System.Text.Json.Serialization;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Success data of a symbol location lookup (LocateSymbol and <c>Search(mode: symbol)</c>).</summary>
public sealed record SymbolSearchResult(
    [property: ResultRecords] IReadOnlyList<SymbolLocation> Matches,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, IHasResponseHints, IOperationSuccess
{
    /// <summary>Facts the engine reports for Rendering to turn into hints; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>Advice for the caller, lifted onto the response envelope; never part of the payload.</summary>
    [JsonIgnore]
    public IReadOnlyList<ResponseHint>? ResponseHints { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
