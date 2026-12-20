using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Builds typed arguments for a call to the Asyncify tool.</summary>
public sealed class AsyncifyCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Asyncify";

    /// <summary>The <c>projectName</c> argument.</summary>
    public static CallArg<AsyncifyCallArgs> ProjectName(string value) => new("projectName", value);
}
