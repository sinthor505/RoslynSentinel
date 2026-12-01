namespace RoslynSentinel.Common.Data;

public record TestComplexityReport(string MethodName, int CyclomaticComplexity, List<string> ConditionalsToTest);
