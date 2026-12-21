using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the GetFileOutline tool.</summary>
public sealed class GetFileOutlineCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "GetFileOutline";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<GetFileOutlineCallArgs> FilePath(string value) => new("filePath", value);
}
