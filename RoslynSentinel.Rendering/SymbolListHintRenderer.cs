using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="SymbolListHint"/> into a listing of the declarations of the kind, from the ListAll tool when it is callable,
/// else into a symbol search by declaration kind. The result never names a tool that is not callable in the active toolset.
/// </summary>
public sealed class SymbolListHintRenderer : FactRenderer<SymbolListHint>
{
    /// <summary>Purpose text for the hint that lists the declarations of a kind.</summary>
    public const string ListPurpose = "to list the declarations of this kind.";

    /// <summary>Purpose text for the hint that searches the declarations of a kind when the listing tool is not callable.</summary>
    public const string SearchPurpose = "to search the declarations of this kind.";

    /// <summary>One sample fact with a project filter (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<SymbolListHint> SampleFacts =>
    [
        new("class", "Sample"),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(SymbolListHint fact, RenderContext context)
    {
        var listArguments = new List<CallArg<ListAllCallArgs>> { ListAllCallArgs.Kind(fact.Kind) };
        if (!string.IsNullOrEmpty(fact.ProjectName))
        {
            listArguments.Add(ListAllCallArgs.ProjectName(fact.ProjectName));
        }

        var list = CallBuilder.Call(context, ListPurpose, listArguments.ToArray());
        if (list is not null)
        {
            return [list];
        }

        // NOTE: Search listings are capped at 30 rows, so this list may be partial; the Search response reports the truncation itself.
        var searchArguments = new List<CallArg<SearchCallArgs>> { SearchCallArgs.Mode(fact.Kind) };
        if (!string.IsNullOrEmpty(fact.ProjectName))
        {
            searchArguments.Add(SearchCallArgs.ProjectName(fact.ProjectName));
        }

        var search = CallBuilder.Call(context, SearchPurpose, searchArguments.ToArray());
        return search is null ? [] : [search];
    }
}
