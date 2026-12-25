using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the Git tool.</summary>
public sealed class GitCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Git";

    /// <summary>The <c>operation</c> argument, spelled as the enum's lowercase wire name.</summary>
    public static CallArg<GitCallArgs> Operation(GitOperation value) => new("operation", value.ToString());

    /// <summary>The <c>paths</c> argument.</summary>
    public static CallArg<GitCallArgs> Paths(string value) => new("paths", value);

    /// <summary>The <c>hunkIds</c> argument.</summary>
    public static CallArg<GitCallArgs> HunkIds(string value) => new("hunkIds", value);

    /// <summary>The <c>hunkFingerprint</c> argument.</summary>
    public static CallArg<GitCallArgs> HunkFingerprint(string value) => new("hunkFingerprint", value);

    /// <summary>The <c>ref</c> argument.</summary>
    public static CallArg<GitCallArgs> Ref(string value) => new("ref", value);
}
