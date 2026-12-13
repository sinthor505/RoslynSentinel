namespace RoslynSentinel.Engines.Advanced.Data;

public record ProjectHealthSummary(string ProjectName, int TotalIssues, List<IssueCategoryCount> IssuesByCategory);
