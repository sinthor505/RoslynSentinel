using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record SecurityIssueReport(FilePathWrapper FilePath, int Line, int Column, string IssueType, string Description);
