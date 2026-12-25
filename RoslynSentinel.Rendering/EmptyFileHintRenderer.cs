using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="EmptyFileHint"/> into a whole-file write of the empty file.</summary>
public sealed class EmptyFileHintRenderer : FactRenderer<EmptyFileHint>
{
    /// <summary>Purpose text for the whole-file write.</summary>
    public const string Purpose = "to write the file's full content.";

    private const string ContentPlaceholder = "<content>";

    /// <summary>One sample: a file (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<EmptyFileHint> SampleFacts =>
    [
        new EmptyFileHint("Sample.cs"),
    ];

    /// <summary>Renders the WriteFile call; empty when the WriteFile tool is not callable.</summary>
    /// <param name="fact">The empty-file fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(EmptyFileHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            WriteFileCallArgs.Operation(WriteFileOperation.ReplaceFile),
            WriteFileCallArgs.FilePath(fact.FilePath),
            WriteFileCallArgs.Content(ContentPlaceholder));
        return hint is null ? [] : [hint];
    }
}
