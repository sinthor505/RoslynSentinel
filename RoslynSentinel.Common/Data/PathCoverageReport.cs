namespace RoslynSentinel.Common.Data;

public record PathCoverageReport(string MethodName, List<string> BranchesToTest);
