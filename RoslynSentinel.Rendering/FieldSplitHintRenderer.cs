using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="FieldSplitHint"/> into the ReplaceSnippet call that splits the declaration into one per name.</summary>
public sealed class FieldSplitHintRenderer : FactRenderer<FieldSplitHint>
{
    /// <summary>Purpose text for the ReplaceSnippet call that splits the declaration.</summary>
    public const string Purpose = "to split it into one declaration per name; repeat the refused call afterwards.";

    /// <summary>One sample: a two-variable field split into two declarations (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<FieldSplitHint> SampleFacts =>
    [
        new FieldSplitHint("Sample.cs", "int a, b;", "int a;\nint b;", 3),
    ];

    /// <summary>Renders the ReplaceSnippet call for the split; empty when the ReplaceSnippet tool is not callable.</summary>
    /// <param name="fact">The field-split fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(FieldSplitHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            ReplaceSnippetCallArgs.Action(ProposedChangeAction.apply),
            ReplaceSnippetCallArgs.FilePath(fact.FilePath),
            ReplaceSnippetCallArgs.OldContent(fact.OldContent),
            ReplaceSnippetCallArgs.NewContent(fact.NewContent),
            ReplaceSnippetCallArgs.MatchLine(fact.Line.ToString(CultureInfo.InvariantCulture)));
        return hint is null ? [] : [hint];
    }
}
