using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ReplaceSnippet tool.</summary>
public sealed class ReplaceSnippetCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ReplaceSnippet";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ReplaceSnippetCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>action</c> argument, spelled as the enum member name.</summary>
    public static CallArg<ReplaceSnippetCallArgs> Action(ProposedChangeAction value) => new("action", value.ToString());

    /// <summary>The <c>matchLine</c> argument, passed as its wire string (for example "12").</summary>
    public static CallArg<ReplaceSnippetCallArgs> MatchLine(string value) => new("matchLine", value);

    /// <summary>The <c>oldContent</c> argument.</summary>
    public static CallArg<ReplaceSnippetCallArgs> OldContent(string value) => new("oldContent", value);

    /// <summary>The <c>newContent</c> argument.</summary>
    public static CallArg<ReplaceSnippetCallArgs> NewContent(string value) => new("newContent", value);
}
