using System.Collections.Generic;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="CompileCheckHint"/> into a Build call for the file.</summary>
public sealed class CompileCheckHintRenderer : FactRenderer<CompileCheckHint>
{
    /// <summary>Purpose text for the Build call.</summary>
    public const string Purpose = "to check the file compiles, then repeat the call.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<CompileCheckHint> SampleFacts =>
    [
        new CompileCheckHint("Sample.cs"),
    ];

    /// <summary>Renders the Build call; empty when the tool is not callable.</summary>
    /// <param name="fact">The compile-check fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(CompileCheckHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            BuildCallArgs.Scope(ScopeLevel.file),
            BuildCallArgs.ScopeName(fact.FilePath));
        return hint is null ? [] : [hint];
    }
}
