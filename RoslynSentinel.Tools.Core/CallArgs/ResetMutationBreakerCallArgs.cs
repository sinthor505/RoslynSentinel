using RoslynSentinel.Common;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the ResetMutationBreaker tool, which takes only the reason.</summary>
public sealed class ResetMutationBreakerCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ResetMutationBreaker";
}
