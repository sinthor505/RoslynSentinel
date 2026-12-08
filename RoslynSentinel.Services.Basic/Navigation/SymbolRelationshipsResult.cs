using System.Text.Json.Serialization;

using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>QuerySymbolRelationships and <c>Search(mode: attribute)</c> success data.</summary>
public sealed record SymbolRelationshipsResult(
    [property: ResultRecords, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<object>? Relationships,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    /// <summary>
    /// Broaden-on-empty results: one list per relationship kind, written as arrays beside the other properties so
    /// SequencePager's default rule pages them. Not positional: extension data cannot bind to a constructor parameter.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, object>? BroadenedKinds { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
