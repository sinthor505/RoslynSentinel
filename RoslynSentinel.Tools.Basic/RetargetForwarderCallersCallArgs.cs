using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the RetargetForwarderCallers tool.</summary>
public sealed class RetargetForwarderCallersCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "RetargetForwarderCallers";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<RetargetForwarderCallersCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>className</c> argument.</summary>
    public static CallArg<RetargetForwarderCallersCallArgs> ClassName(string value) => new("className", value);

    /// <summary>The <c>removeForwarders</c> argument, passed as its wire string (<c>true</c> or <c>false</c>).</summary>
    public static CallArg<RetargetForwarderCallersCallArgs> RemoveForwarders(string value) => new("removeForwarders", value);
}
