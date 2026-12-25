using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Names the EditSnippets tool for a rendered call.</summary>
/// <remarks>No factory for <c>edits</c>: it is an array, which a call argument cannot carry, so a rendered call shows its placeholder.</remarks>
public sealed class EditSnippetsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "EditSnippets";

    /// <summary>The <c>action</c> argument, spelled as the enum member name.</summary>
    public static CallArg<EditSnippetsCallArgs> Action(ProposedChangeAction value) => new("action", value.ToString());
}
