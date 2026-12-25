using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// Result shape for Member(operation: view, memberName: ...) - one member's declaration source
/// (doc comment, attributes, body/initializer) plus its line range. Mirrors the record
/// ReadMemberSourceAsync returns (SymbolNavigationEngine.MemberSourceInfo), unchanged rather than
/// reprojected. Source is capped at 200 lines and cut at a whole line when over the inline budget;
/// Member.IsComplete is false when it was truncated either way, and NextStartLine is the file line to continue at
/// with ReadFile(startLine). The ReadFile paging switch (ReadFilePagingOptions) does not affect member reads.
/// </summary>
public record MemberSourceViewResult(
    SymbolNavigationEngine.MemberSourceInfo Member,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<RoslynSentinel.Common.ResultContract.OtherDataItem>? OtherData = null,
    [property: System.Text.Json.Serialization.JsonPropertyOrder(-1), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? NextStartLine = null,
    [property: System.Text.Json.Serialization.JsonPropertyOrder(-1), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RoslynSentinel.Common.Paging.ReadNotice? Notice = null) : RoslynSentinel.Common.ResultContract.IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
{
    /// <summary>The automatic pick the read made; null when there was none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.SelectionFact? Selection
    {
        get; init;
    }

    public object WithOtherData(IReadOnlyList<RoslynSentinel.Common.ResultContract.OtherDataItem> items) => this with { OtherData = RoslynSentinel.Common.ResultContract.OtherDataItem.Merge(OtherData, items) };
}
