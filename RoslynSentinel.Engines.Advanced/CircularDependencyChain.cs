namespace RoslynSentinel.Engines.Advanced;

public record CircularDependencyChain(List<string> Cycle, string CycleType, List<string?> FilePaths);
