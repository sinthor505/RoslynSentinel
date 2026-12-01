namespace RoslynSentinel.Common;

public record SecurityIssueReport(FilePathWrapper FilePath, int Line, int Column, string IssueType, string Description);
