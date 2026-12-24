using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

public record ReverseCallGraphNode(
    string MethodName,
    string ContainingType,
    string? FilePath,
    int? Line,
    List<ReverseCallGraphNode> Callers
) : IOperationSuccess;
