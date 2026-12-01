namespace RoslynSentinel.Common.Data;

public record CircularDependencyChain(List<string> Cycle, string CycleType, List<string?> FilePaths);
