using System.Text.Json.Serialization;

using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Core.Navigation;

/// <summary>QuerySymbolRelationships and <c>Search(mode: attribute)</c> success data.</summary>
public sealed record SymbolRelationshipsResult(
    [property: ResultRecords, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<object>? Relationships,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, ISelectionResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the service reports for Rendering to turn into hints; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    /// <summary>The automatic type pick the query made; null when there was none.</summary>
    [JsonIgnore]
    public SelectionFact? Selection { get; init; }

    /// <summary>
    /// Broaden-on-empty results: one list per relationship kind, written as arrays beside the other properties so
    /// SequencePager's default rule pages them. Not positional: extension data cannot bind to a constructor parameter.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, object>? BroadenedKinds { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
