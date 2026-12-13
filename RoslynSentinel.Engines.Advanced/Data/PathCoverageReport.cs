namespace RoslynSentinel.Engines.Advanced.Data;

public record PathCoverageReport(string MethodName, List<string> BranchesToTest);
