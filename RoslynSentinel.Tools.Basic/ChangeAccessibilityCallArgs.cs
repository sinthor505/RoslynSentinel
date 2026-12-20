using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ChangeAccessibility tool.</summary>
public sealed class ChangeAccessibilityCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ChangeAccessibility";

    /// <summary>The <c>targetName</c> argument.</summary>
    public static CallArg<ChangeAccessibilityCallArgs> TargetName(string value) => new("targetName", value);

    /// <summary>The <c>accessibility</c> argument, passed as its wire string (for example "protected internal").</summary>
    public static CallArg<ChangeAccessibilityCallArgs> Accessibility(string value) => new("accessibility", value);

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ChangeAccessibilityCallArgs> FilePath(string value) => new("filePath", value);
}
