using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Renders file-not-found facts into the next-call hints that resolve them.</summary>
public sealed class FileNotFoundHintRenderer : FactRenderer<FileNotFoundHint>
{
    /// <summary>Purpose text for the hint that lists the solution's files when the path names a directory.</summary>
    public const string IsDirectoryPurpose = "to list the files of the loaded solution.";

    /// <summary>Purpose text for the hint that lists every file when no similar name exists.</summary>
    public const string NoSimilarNamePurpose = "to list every file in the solution. A file not in that list does not exist in this solution.";

    /// <summary>Purpose text for the hint that loads the solution holding a file outside it.</summary>
    public const string OutsideSolutionPurpose = "to work on that file. This replaces the currently loaded solution.";

    /// <summary>Purpose text for the hint that reads a file at the path the server moved it to.</summary>
    public const string MovedByServerPurpose = "to read the file at its new path.";

    /// <summary>Purpose text for the hint that reads a similarly named candidate file.</summary>
    public const string CandidatePurpose = "to read this candidate file.";

    /// <summary>One sample fact per FileNotFoundHintKey member, listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<FileNotFoundHint> SampleFacts =>
    [
        new(FileNotFoundHintKey.IsDirectory, "Sample.cs"),
    new(FileNotFoundHintKey.OutsideSolution, "Sample.cs"),
    new(FileNotFoundHintKey.MovedByServer, "Sample.cs"),
    new(FileNotFoundHintKey.Candidate, "Sample.cs"),
    new(FileNotFoundHintKey.NoSimilarName, "Sample.cs"),
];

    /// <summary>Renders the hint for the fact's key; empty when no hint applies.</summary>
    /// <param name="fact">The file-not-found fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(FileNotFoundHint fact, RenderContext context)
    {
        ResponseHint? hint = fact.Key switch
        {
            FileNotFoundHintKey.IsDirectory => ListSolutionItems(context, IsDirectoryPurpose),
            FileNotFoundHintKey.NoSimilarName => ListSolutionItems(context, NoSimilarNamePurpose),
            FileNotFoundHintKey.OutsideSolution when !string.IsNullOrEmpty(fact.Path) =>
                CallBuilder.Call(context, OutsideSolutionPurpose, LoadSolutionCallArgs.SolutionPath(fact.Path))
                ?? new ResponseHint(ResponseHintKind.Caveat, $"{fact.Path} is outside the loaded solution, and no tool available here can load another solution, so the file cannot be opened in this session."),
            FileNotFoundHintKey.MovedByServer when !string.IsNullOrEmpty(fact.Path) =>
                CallBuilder.Call(context, MovedByServerPurpose, ReadFileCallArgs.FilePath(fact.Path)),
            FileNotFoundHintKey.Candidate when !string.IsNullOrEmpty(fact.Path) =>
                CallBuilder.Call(context, CandidatePurpose, ReadFileCallArgs.FilePath(fact.Path)),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }

    /// <summary>Suggests listing every file of the solution.</summary>
    private static ResponseHint? ListSolutionItems(RenderContext context, string purpose) =>
        CallBuilder.Call(context, purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.all));
}
