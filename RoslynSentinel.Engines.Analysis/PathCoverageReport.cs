namespace RoslynSentinel.Engines.Analysis;

public record PathCoverageReport(string MethodName, List<string> BranchesToTest);
