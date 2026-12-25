using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders the fallback <see cref="TargetNotFoundHint"/> into a hint toward a search tool that is callable in the active toolset.</summary>
public sealed class TargetNotFoundHintRenderer : FactRenderer<TargetNotFoundHint>
{
    /// <summary>Search mode that finds a symbol by name.</summary>
    public const string SymbolMode = "symbol";

    /// <summary>Purpose text for the hint that searches for a missing symbol by name.</summary>
    public const string SymbolPurpose = "to find where the symbol is declared.";

    /// <summary>Purpose text for the hint that lists the files of the loaded solution.</summary>
    public const string FilePurpose = "to list the files of the loaded solution.";

    /// <summary>Pending reason for a missing symbol whose name is unknown.</summary>
    public const string SymbolNoNamePendingReason = "a symbol was not found and its name is unknown, so no search query can be built";

    /// <summary>Pending reason for a missing git target.</summary>
    public const string GitTargetPendingReason = "a git target was not found and no hint call lists git targets";

    /// <summary>Pending reason for a missing target whose kind has no mapped lookup call.</summary>
    public const string OtherPendingReason = "a target of this kind was not found and no lookup call is mapped to its kind";

    /// <summary>One sample fact per TargetNotFoundHintKey member, listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<TargetNotFoundHint> SampleFacts =>
    [
        new(TargetNotFoundHintKey.Symbol, MissingTargetKinds.Class, "Sample"),
        new(TargetNotFoundHintKey.File, MissingTargetKinds.File, "Sample.cs"),
        new(TargetNotFoundHintKey.GitTarget, MissingTargetKinds.GitTarget, "Sample"),
        new(TargetNotFoundHintKey.Other, MissingTargetKinds.Snippet, "Sample"),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(TargetNotFoundHint fact, RenderContext context)
    {
        ResponseHint? hint = fact.Key switch
        {
            TargetNotFoundHintKey.Symbol when !string.IsNullOrEmpty(fact.MissingTargetName) =>
                CallBuilder.Call(context, SymbolPurpose, SearchCallArgs.Mode(SymbolMode), SearchCallArgs.Query(fact.MissingTargetName)),
            TargetNotFoundHintKey.Symbol => NextSteps.Pending(context, SymbolNoNamePendingReason),
            TargetNotFoundHintKey.File => NextSteps.ListSolution(context, FilePurpose),
            // NOTE: no lookup tool for this target kind yet (a Git listing operation could serve)
            TargetNotFoundHintKey.GitTarget => NextSteps.Pending(context, GitTargetPendingReason),
            // NOTE: no lookup tool for this target kind yet
            TargetNotFoundHintKey.Other => NextSteps.Pending(context, OtherPendingReason),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }
}
