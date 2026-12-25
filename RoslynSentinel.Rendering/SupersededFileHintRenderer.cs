using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SupersededFileHint"/> into a DeleteFile call for the file.</summary>
public sealed class SupersededFileHintRenderer : FactRenderer<SupersededFileHint>
{
    /// <summary>Purpose text for the call that deletes the superseded file.</summary>
    public const string Purpose = "to delete this file, if it is the superseded copy of the duplicated declaration.";

    /// <summary>Purpose text for the ReadFile call that stands in when DeleteFile is not callable.</summary>
    public const string ReadPurpose = "to check the duplicate before removing the superseded copy by an edit, since DeleteFile is not callable here.";

    /// <summary>One sample: a file (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<SupersededFileHint> SampleFacts =>
    [
        new SupersededFileHint("Sample.cs"),
    ];

    /// <summary>Renders the DeleteFile call; a ReadFile call on the same file when DeleteFile is not callable.</summary>
    /// <param name="fact">The superseded-file fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SupersededFileHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose, DeleteFileCallArgs.FilePath(fact.FilePath))
            ?? CallBuilder.Call(context, ReadPurpose, ReadFileCallArgs.FilePath(fact.FilePath));
        return hint is null ? [] : [hint];
    }
}
