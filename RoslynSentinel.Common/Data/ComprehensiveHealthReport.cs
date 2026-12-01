namespace RoslynSentinel.Common.Data;

/// <summary>SkippedRules lists the catalog analyzer rules disabled when the report was generated, in catalog order; empty when none, so a missing finding category can be told apart from a skipped rule.</summary>
public record ComprehensiveHealthReport(
    int TotalIssues,
    List<IssueCategoryCount> TotalIssuesByCategory,
    List<ProjectHealthSummary> ProjectSummaries,
    bool HasMoreData,
    int? NextProjectOffset,
    string StatusMessage,
    List<string> SkippedRules);
