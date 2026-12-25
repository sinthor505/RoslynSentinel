using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="TypeFileSyncHint"/> into a SyncTypeAndFilename call.</summary>
public sealed class TypeFileSyncHintRenderer : FactRenderer<TypeFileSyncHint>
{
    // The fact is only raised while another file holds the target name, and the call is refused until that file is gone.
    private const string Purpose = "to rename the file to match its type, after the file that already has that name is renamed or deleted.";

    /// <summary>One sample: a file (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<TypeFileSyncHint> SampleFacts =>
    [
        new TypeFileSyncHint("Sample.cs", "Sample"),
    ];

    /// <summary>Renders the SyncTypeAndFilename call; empty when the tool is not callable.</summary>
    /// <param name="fact">The file-sync fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(TypeFileSyncHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose,
            SyncTypeAndFilenameCallArgs.FilePath(fact.FilePath),
            SyncTypeAndFilenameCallArgs.TargetTypeName(fact.TypeName));
        return hint is null ? [] : [hint];
    }
}
