using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the Search tool.</summary>
public sealed class SearchCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Search";

    /// <summary>The <c>mode</c> argument, passed as the wire string (for example <c>method</c>).</summary>
    public static CallArg<SearchCallArgs> Mode(string value) => new("mode", value);

    /// <summary>The <c>query</c> argument.</summary>
    public static CallArg<SearchCallArgs> Query(string value) => new("query", value);

    /// <summary>The <c>projectName</c> argument.</summary>
    public static CallArg<SearchCallArgs> ProjectName(string value) => new("projectName", value);

    /// <summary>The <c>containerName</c> argument.</summary>
    public static CallArg<SearchCallArgs> ContainerName(string value) => new("containerName", value);

    /// <summary>The <c>includeTests</c> argument, passed as its wire string (<c>true</c> or <c>false</c>).</summary>
    public static CallArg<SearchCallArgs> IncludeTests(string value) => new("includeTests", value);
}
