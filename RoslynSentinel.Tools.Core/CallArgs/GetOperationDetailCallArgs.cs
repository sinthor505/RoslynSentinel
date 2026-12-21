using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the GetOperationDetail tool.</summary>
public sealed class GetOperationDetailCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "GetOperationDetail";

    /// <summary>The <c>changeId</c> argument.</summary>
    public static CallArg<GetOperationDetailCallArgs> ChangeId(string value) => new("changeId", value);

    /// <summary>The <c>filter</c> argument.</summary>
    public static CallArg<GetOperationDetailCallArgs> Filter(string value) => new("filter", value);
}
