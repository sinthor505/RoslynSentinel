using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the Member tool.</summary>
public sealed class MemberCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Member";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<MemberCallArgs> Operation(MemberAction value) => new("operation", value.ToString());
}
