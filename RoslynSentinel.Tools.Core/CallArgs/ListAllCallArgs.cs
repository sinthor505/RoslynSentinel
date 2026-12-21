using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the ListAll tool.</summary>
public sealed class ListAllCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ListAll";

    /// <summary>The <c>kind</c> argument, passed as its wire string (for example "all" or "enum member").</summary>
    public static CallArg<ListAllCallArgs> Kind(string value) => new("kind", value);

    /// <summary>The <c>projectName</c> argument.</summary>
    public static CallArg<ListAllCallArgs> ProjectName(string value) => new("projectName", value);
}
