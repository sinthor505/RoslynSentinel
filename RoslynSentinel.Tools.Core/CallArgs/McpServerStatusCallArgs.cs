using RoslynSentinel.Common;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the McpServerStatus tool; every call-specific argument is optional.</summary>
public sealed class McpServerStatusCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "McpServerStatus";
}
