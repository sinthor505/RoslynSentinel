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

    /// <summary>The <c>memberName</c> argument.</summary>
    public static CallArg<ReadFileCallArgs> MemberName(string value) => new("memberName", value);

    /// <summary>The <c>containerName</c> argument.</summary>
    public static CallArg<ReadFileCallArgs> ContainerName(string value) => new("containerName", value);

    /// <summary>The <c>startLine</c> argument, passed as its wire string (for example "12").</summary>
    public static CallArg<ReadFileCallArgs> StartLine(string value) => new("startLine", value);

    /// <summary>The <c>endLine</c> argument, passed as its wire string (for example "12").</summary>
    public static CallArg<ReadFileCallArgs> EndLine(string value) => new("endLine", value);
}
