using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

public record CallGraphNode(
    string MethodName,
    string ContainingType,
    string? FilePath,
    int? Line,
    List<CallGraphNode> Callees
) : IOperationSuccess;
