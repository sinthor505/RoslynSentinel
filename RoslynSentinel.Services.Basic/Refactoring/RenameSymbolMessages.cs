using RoslynSentinel.Services.Core.Hints;
namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// RenameSymbol's selector refusal and snippet-route texts, defined once.
/// </summary>
internal static class RenameSymbolMessages
{
    public const string BothSelectors =
        "Both selectors were given. RenameSymbol takes either docCommentId with projectName, or filePath with contextSnippet and symbolName " +
        "(lineBefore and lineAfter belong to the second).";

    public const string NoSelector =
        "No target was given. RenameSymbol takes either docCommentId with projectName, or filePath with contextSnippet and symbolName " +
        "(a parameter or local has no docCommentId).";

    public const string IncompleteSnippetSelector =
        "The snippet selector is incomplete: filePath, contextSnippet and symbolName are all needed (symbolName is the current name to rename).";

    public static string DocCommentIdWithoutProjectName =>
        "docCommentId needs projectName: the project name returned with the id by " +
        ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "<symbol name>")) + ".";

    public const string ReadyCallsLead = "One call per candidate:";

    /// <summary>The name is not written in the matched text.</summary>
    public static string NameNotInSnippet(string filePath, string contextSnippet, string symbolName, string identifiers) =>
        $"contextSnippet \"{contextSnippet}\" in '{filePath}' does not contain the identifier '{symbolName}' (compared case-sensitively). " +
        $"Identifiers in the matched text: {identifiers}.";

    /// <summary>The name is written in the matched text but no occurrence binds to a symbol declared in source.</summary>
    public static string NameNotDeclaredInSource(string filePath, string contextSnippet, string symbolName, string identifiers) =>
        $"'{symbolName}' occurs in contextSnippet \"{contextSnippet}\" in '{filePath}', but no occurrence resolves to a symbol declared in the loaded source " +
        $"(a framework or package symbol cannot be renamed). Identifiers in the matched text: {identifiers}.";

    /// <summary>The file is linked into several projects and projectName is not one of them.</summary>
    public static string ProjectDoesNotContainFile(string filePath, string projectName, string containingProjects) =>
        $"projectName '{projectName}' does not contain '{filePath}'. Projects that contain it: {containingProjects}.";
}
