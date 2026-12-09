using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the McpServerControl tool.</summary>
public sealed class McpServerControlCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "McpServerControl";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<McpServerControlCallArgs> Operation(AdminTools.McpServerControlOperation value) => new("operation", value.ToString());

    /// <summary>The <c>pid</c> argument, passed as its string form.</summary>
    public static CallArg<McpServerControlCallArgs> Pid(string value) => new("pid", value);
}
