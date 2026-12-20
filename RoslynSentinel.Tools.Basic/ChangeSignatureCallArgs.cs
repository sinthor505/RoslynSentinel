using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ChangeSignature tool.</summary>
public sealed class ChangeSignatureCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ChangeSignature";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ChangeSignatureCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>methodName</c> argument.</summary>
    public static CallArg<ChangeSignatureCallArgs> MethodName(string value) => new("methodName", value);
}
