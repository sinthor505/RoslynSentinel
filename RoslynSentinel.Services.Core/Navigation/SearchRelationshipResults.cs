using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Services.Core.Navigation;

// No [ResultRecords] on these records, deliberately: SequencePager.ResolveSequence treats a non-empty declared list as the
// only sequence, so declaring Callers would drop Implementations out of paging. The default sequence pages every list here.

/// <summary><c>Search(mode: callers)</c> success data.</summary>
public record CallersSearchResult(
    List<CallerInfo> Callers,
    ListSummary Summary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, ISelectionResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the service reports for Rendering to turn into hints; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public SelectionFact? Selection { get; init; }

    /// <summary>Doc-comment id of the resolved target, set only on a zero-result search.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResolvedTargetDocCommentId { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}

/// <summary><c>Search(mode: implementations)</c> success data.</summary>
public record ImplementationsSearchResult(
    List<ImplementationInfo> Implementations,
    ListSummary Summary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, ISelectionResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the service reports for Rendering to turn into hints; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public SelectionFact? Selection { get; init; }

    /// <summary>Doc-comment id of the resolved target, set only on a zero-result search.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResolvedTargetDocCommentId { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}

/// <summary><c>Search(mode: references)</c> success data: callers and implementations together.</summary>
public record ReferencesSearchResult(
    List<CallerInfo> Callers,
    List<ImplementationInfo> Implementations,
    ListSummary Summary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, ISelectionResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the service reports for Rendering to turn into hints; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public SelectionFact? Selection { get; init; }

    /// <summary>Doc-comment id of the resolved target, set only on a zero-result search.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResolvedTargetDocCommentId { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
