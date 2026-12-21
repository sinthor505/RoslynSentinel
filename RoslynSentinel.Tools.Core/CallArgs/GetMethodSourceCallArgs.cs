using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the GetMethodSource tool.</summary>
public sealed class GetMethodSourceCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "GetMethodSource";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<GetMethodSourceCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>methodName</c> argument.</summary>
    public static CallArg<GetMethodSourceCallArgs> MethodName(string value) => new("methodName", value);
}
