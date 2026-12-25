using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the SemanticFindReplace tool.</summary>
public sealed class SemanticFindReplaceCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "SemanticFindReplace";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<SemanticFindReplaceCallArgs> Operation(SemanticReplaceOperation value) => new("operation", value.ToString());

    /// <summary>The <c>mode</c> argument, spelled as the enum member name.</summary>
    public static CallArg<SemanticFindReplaceCallArgs> Mode(SemanticReplaceMode value) => new("mode", value.ToString());

    /// <summary>The <c>symbol</c> argument.</summary>
    public static CallArg<SemanticFindReplaceCallArgs> Symbol(string value) => new("symbol", value);

    /// <summary>The <c>factory</c> argument.</summary>
    public static CallArg<SemanticFindReplaceCallArgs> Factory(string value) => new("factory", value);
}
