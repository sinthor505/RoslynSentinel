using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the DeleteFile tool.</summary>
public sealed class DeleteFileCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "DeleteFile";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<DeleteFileCallArgs> FilePath(string value) => new("filePath", value);
}
