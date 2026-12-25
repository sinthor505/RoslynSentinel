using System.Collections.Generic;
using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Where a declared type belongs, or why the tool leaves it alone.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Placement
{
    Stays,
    Moves,
    Unused,
    TestOnly
}

/// <summary>
/// One declared type with its placement verdict and the consumer sets behind it. TypeName, UsedType,
/// EnclosingType and UsedByTypes entries all hold the walker's KeyOf string (namespace-qualified metadata
/// name with arity, e.g. RoslynSentinel.Common.Result`1). FilePath is the absolute path of the lexically
/// first declaration (ordinal); other partial-type files are ignored in v1.
/// </summary>
public sealed record TypePlacement(
    string TypeName,
    string FilePath,
    ListAllKind Kind,
    Placement Placement,
    IReadOnlyList<string> PlacementCandidates,
    IReadOnlyList<string> ExternalConsumers,
    IReadOnlyList<string> EffectiveConsumers,
    IReadOnlyList<string> PinnedBy,
    IReadOnlyList<string> TestConsumers);

/// <summary>Counts of types that share one placement verdict and candidate list.</summary>
public sealed record PlacementGroup(Placement Placement, IReadOnlyList<string> PlacementCandidates, int TypeCount);

/// <summary>Result of the TypeConsumers tool: grouped summary plus one row per declared type.</summary>
public sealed record TypeConsumersResult(
    string Project,
    bool IncludeTests,
    int TypeCount,
    IReadOnlyList<PlacementGroup> Groups,
    [property: ResultRecords] IReadOnlyList<TypePlacement> Types) : IOperationSuccess;

/// <summary>Result of the SuggestTypePlacement tool: projects considered and the narrowest shared home.</summary>
public sealed record SuggestTypePlacementResult(IReadOnlyList<string> Projects, IReadOnlyList<string> PlacementCandidates) : IOperationSuccess;

/// <summary>
/// Walker input for one declared type: its consumers and the types it uses. PinsUsedTypes is true for
/// types the tool never lists or moves in v1, i.e. delegates: their uses of other types pin those types.
/// </summary>
public sealed record DeclaredTypeUsage(
    string TypeName,
    string FilePath,
    ListAllKind Kind,
    IReadOnlySet<string> ProductionConsumers,
    IReadOnlySet<string> TestConsumers,
    IReadOnlySet<string> UsedByTypes,
    bool UsedByUnattributedCode,
    bool PinsUsedTypes);

/// <summary>One type-to-type use found by the walker: the used type and the type whose body contains the use.</summary>
public sealed record TypeUse(string UsedType, string? EnclosingType);
