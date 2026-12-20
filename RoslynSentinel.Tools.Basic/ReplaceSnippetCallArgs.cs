using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ReplaceSnippet tool.</summary>
public sealed class ReplaceSnippetCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ReplaceSnippet";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ReplaceSnippetCallArgs> FilePath(string value) => new("filePath", value);
}
