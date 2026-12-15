using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ReadFile tool.</summary>
public sealed class ReadFileCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ReadFile";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ReadFileCallArgs> FilePath(string value) => new("filePath", value);
}
