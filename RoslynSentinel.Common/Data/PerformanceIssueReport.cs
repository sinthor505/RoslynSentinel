using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record PerformanceIssueReport(FilePathWrapper FilePath, int Line, int Column, string IssueType, string Description);
