using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="TypeReplaceHint"/> into a ReplaceSnippet or ReplaceRange call for the declaration.</summary>
public sealed class TypeReplaceHintRenderer : FactRenderer<TypeReplaceHint>
{
    /// <summary>Purpose text; the {0} slot is the declaration's first line.</summary>
    public const string Purpose = "to replace the text of the type declaration starting at line {0}.";

    /// <summary>Placeholder for the replacement text.</summary>
    public const string NewContentPlaceholder = "<the new declaration>";

    private const string OldContentPlaceholder = "<the declaration's line>";

    private const string FirstLinePlaceholder = "<first line of the declaration>";

    private const string LastLinePlaceholder = "<last line of the declaration>";

    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<TypeReplaceHint> SampleFacts =>
    [
        new TypeReplaceHint(TypeReplaceHintKey.SingleLine, "Sample.cs", 3, "record Point(int X);", null, null),
        new TypeReplaceHint(TypeReplaceHintKey.Range, "Sample.cs", 3, null, "class Worker", "}"),
    ];

    /// <summary>Renders the call for the fact's key; empty when that key's tool is not callable.</summary>
    /// <param name="fact">The type-replace fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(TypeReplaceHint fact, RenderContext context)
    {
        var purpose = string.Format(CultureInfo.InvariantCulture, Purpose, fact.MatchLine);
        var hint = fact.Key switch
        {
            TypeReplaceHintKey.SingleLine => CallBuilder.Call(
                context,
                purpose,
                ReplaceSnippetCallArgs.Action(ProposedChangeAction.apply),
                ReplaceSnippetCallArgs.FilePath(fact.FilePath),
                ReplaceSnippetCallArgs.MatchLine(fact.MatchLine.ToString(CultureInfo.InvariantCulture)),
                ReplaceSnippetCallArgs.OldContent(fact.OldContent ?? OldContentPlaceholder),
                ReplaceSnippetCallArgs.NewContent(NewContentPlaceholder)),
            TypeReplaceHintKey.Range => CallBuilder.Call(
                context,
                purpose,
                ReplaceRangeCallArgs.FilePath(fact.FilePath),
                ReplaceRangeCallArgs.FirstLineText(fact.FirstLineText ?? FirstLinePlaceholder),
                ReplaceRangeCallArgs.LastLineText(fact.LastLineText ?? LastLinePlaceholder),
                ReplaceRangeCallArgs.NewContent(NewContentPlaceholder)),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }
}
