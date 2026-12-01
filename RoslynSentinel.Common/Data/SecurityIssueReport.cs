using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record SecurityIssueReport(FilePathWrapper FilePath, int Line, int Column, string IssueType, string Description);
