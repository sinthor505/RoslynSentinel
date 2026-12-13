namespace RoslynSentinel.Engines.Basic.Data;

public record CallGraphNode(
    string MethodName,
    string ContainingType,
    string? FilePath,
    int? Line,
    List<CallGraphNode> Callees
);
