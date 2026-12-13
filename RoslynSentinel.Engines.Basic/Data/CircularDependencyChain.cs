namespace RoslynSentinel.Engines.Basic.Data;

public record CircularDependencyChain(List<string> Cycle, string CycleType, List<string?> FilePaths);
