using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Core;

/// <summary>Builds typed arguments for a call to the ListSolutionItems tool.</summary>
public sealed class ListSolutionItemsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ListSolutionItems";

    /// <summary>The <c>kind</c> argument, spelled as the enum member name.</summary>
    public static CallArg<ListSolutionItemsCallArgs> Kind(SolutionItemsKind value) => new("kind", value.ToString());
}
