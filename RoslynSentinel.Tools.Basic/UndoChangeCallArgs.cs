using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the UndoChange tool.</summary>
public sealed class UndoChangeCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "UndoChange";

    /// <summary>The <c>changeId</c> argument.</summary>
    public static CallArg<UndoChangeCallArgs> ChangeId(string value) => new("changeId", value);
}
