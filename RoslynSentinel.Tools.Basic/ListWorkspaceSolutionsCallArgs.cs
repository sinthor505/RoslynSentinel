using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ListWorkspaceSolutions tool.</summary>
public sealed class ListWorkspaceSolutionsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ListWorkspaceSolutions";

    /// <summary>The <c>workspacePath</c> argument.</summary>
    public static CallArg<ListWorkspaceSolutionsCallArgs> WorkspacePath(string value) => new("workspacePath", value);
}
