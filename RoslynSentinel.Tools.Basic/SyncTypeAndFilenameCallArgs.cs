using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the SyncTypeAndFilename tool.</summary>
public sealed class SyncTypeAndFilenameCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "SyncTypeAndFilename";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<SyncTypeAndFilenameCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>targetTypeName</c> argument.</summary>
    public static CallArg<SyncTypeAndFilenameCallArgs> TargetTypeName(string value) => new("targetTypeName", value);
}
