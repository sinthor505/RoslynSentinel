using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ReplaceRange tool.</summary>
public sealed class ReplaceRangeCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ReplaceRange";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ReplaceRangeCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>firstLineText</c> argument.</summary>
    public static CallArg<ReplaceRangeCallArgs> FirstLineText(string value) => new("firstLineText", value);

    /// <summary>The <c>lastLineText</c> argument.</summary>
    public static CallArg<ReplaceRangeCallArgs> LastLineText(string value) => new("lastLineText", value);

    /// <summary>The <c>newContent</c> argument.</summary>
    public static CallArg<ReplaceRangeCallArgs> NewContent(string value) => new("newContent", value);
}
