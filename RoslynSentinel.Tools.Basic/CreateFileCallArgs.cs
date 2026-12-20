using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the CreateFile tool.</summary>
public sealed class CreateFileCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "CreateFile";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<CreateFileCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>content</c> argument.</summary>
    public static CallArg<CreateFileCallArgs> Content(string value) => new("content", value);
}
