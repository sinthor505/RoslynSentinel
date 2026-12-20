using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Names the BridgeAsyncMethods tool for hints.</summary>
public sealed class BridgeAsyncMethodsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "BridgeAsyncMethods";
}
