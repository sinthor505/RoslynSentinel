namespace RoslynSentinel.Engines.Advanced.Data;

public record TestComplexityReport(string MethodName, int CyclomaticComplexity, List<string> ConditionalsToTest);
