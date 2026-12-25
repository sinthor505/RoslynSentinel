using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Advanced.Data;

/// <summary>SkippedRules lists the catalog analyzer rules disabled when the report was generated, in catalog order; empty when none, so a missing finding category can be told apart from a skipped rule.</summary>
public record ComprehensiveHealthReport(
    int TotalIssues,
    List<IssueCategoryCount> TotalIssuesByCategory,
    List<ProjectHealthSummary> ProjectSummaries,
    bool HasMoreData,
    int? NextProjectOffset,
    List<string> SkippedRules,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
