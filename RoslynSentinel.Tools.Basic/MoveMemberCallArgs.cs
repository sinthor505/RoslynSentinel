using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the MoveMember tool.</summary>
public sealed class MoveMemberCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "MoveMember";

    /// <summary>The <c>sourceFilePath</c> argument.</summary>
    public static CallArg<MoveMemberCallArgs> SourceFilePath(string value) => new("sourceFilePath", value);

    /// <summary>The <c>sourceClassName</c> argument.</summary>
    public static CallArg<MoveMemberCallArgs> SourceClassName(string value) => new("sourceClassName", value);

    /// <summary>The <c>memberNames</c> argument, passed as its wire string (a JSON array).</summary>
    public static CallArg<MoveMemberCallArgs> MemberNames(string value) => new("memberNames", value);

    /// <summary>The <c>targetClassName</c> argument.</summary>
    public static CallArg<MoveMemberCallArgs> TargetClassName(string value) => new("targetClassName", value);
}
