using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Names the EditSnippets tool for a rendered call.</summary>
/// <remarks>No argument factories: its edits are an array, which a call argument cannot carry.</remarks>
public sealed class EditSnippetsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "EditSnippets";
}
