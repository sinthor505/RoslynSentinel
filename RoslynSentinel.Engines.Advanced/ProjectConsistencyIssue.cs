namespace RoslynSentinel.Engines.Advanced;

public record ProjectConsistencyIssue(
    string IssueType,
    string Description,
    string ProjectName,
    string? FilePath
);
