using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ExistingFileNameHint"/> into a CreateFile call for the new path.</summary>
public sealed class ExistingFileNameHintRenderer : FactRenderer<ExistingFileNameHint>
{
    /// <summary>Purpose text for the call that creates the new file.</summary>
    public const string Purpose = "to create the new file at its own path, if a second file with this name is intended.";

    private const string ContentPlaceholder = "<content>";

    /// <summary>One sample: a new path and an existing one (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ExistingFileNameHint> SampleFacts =>
    [
        new ExistingFileNameHint("New/Sample.cs", "Old/Sample.cs"),
    ];

    /// <summary>Renders the CreateFile call; empty when the CreateFile tool is not callable.</summary>
    /// <param name="fact">The existing-file-name fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ExistingFileNameHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            CreateFileCallArgs.FilePath(fact.NewPath),
            CreateFileCallArgs.Content(ContentPlaceholder));
        return hint is null ? [] : [hint];
    }
}
