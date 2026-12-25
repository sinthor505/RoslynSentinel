namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Builds typed arguments for a call to the GetLargeResult tool.</summary>
public sealed class GetLargeResultCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "GetLargeResult";

    /// <summary>The <c>resultId</c> argument.</summary>
    public static CallArg<GetLargeResultCallArgs> ResultId(string value) => new("resultId", value);

    /// <summary>The <c>path</c> argument, in the caller's wire shape.</summary>
    public static CallArg<GetLargeResultCallArgs> Path(string value) => new("path", value);
}
