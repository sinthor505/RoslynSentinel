namespace RoslynSentinel.Common.Data;

public record ProjectHealthSummary(string ProjectName, int TotalIssues, List<IssueCategoryCount> IssuesByCategory);
