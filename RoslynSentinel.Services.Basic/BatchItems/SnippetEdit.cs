using RoslynSentinel.Common.Metadata;

namespace RoslynSentinel.Services.Basic.BatchItems;

/// <summary>One edit in a batch <c>ReplaceSnippet</c> call.</summary>
public class SnippetEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    /// <summary>Absolute path of the .cs file this edit applies to.</summary>
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    /// <summary>Text to find and replace; indentation and the amount of spacing may differ from the file.</summary>
    [BatchItemField("Text to find and replace; indentation and the amount of spacing may differ from the file.", Required = true)]
    public string OldContent { get; set; } = "";
    /// <summary>Replacement text, re-indented to the file. May be empty (pure deletion) or longer than OldContent (net insertion).</summary>
    [BatchItemField("Replacement text, re-indented to the file. May be empty (pure deletion) or longer than OldContent (net insertion).", Required = true)]
    public string? NewContent
    {
        get; set;
    }
    /// <summary>Optional line immediately before OldContent, for disambiguation.</summary>
    public string? LineBefore
    {
        get; set;
    }
    /// <summary>Optional line immediately after OldContent, for disambiguation.</summary>
    public string? LineAfter
    {
        get; set;
    }
    /// <summary>Optional name of the member containing the intended OldContent match.</summary>
    [BatchItemField("Optional name of the member containing the intended OldContent match.")]
    public string? WithinMember
    {
        get; set;
    }
    /// <summary>Only needed when OldContent matches more than once: the 1-based start line of the intended match, copied from the ambiguity error. Omit it otherwise.</summary>
    [BatchItemField("Only needed when OldContent matches more than once: the 1-based start line of the intended match, copied from the ambiguity error. Omit it otherwise.")]
    public int? MatchLine
    {
        get; set;
    }
}
