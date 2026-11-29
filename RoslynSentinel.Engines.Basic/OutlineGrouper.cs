using RoslynSentinel.Common;
using System.Collections.Generic;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Groups and filters the flat outline entries into type rows with nested members, and derives paging paths for the grouped result.</summary>
public static class OutlineGrouper
{
    /// <summary>Outline path template for a type row's members; {0} is the type index.</summary>
    public const string TypesMembersPathTemplate = "successData.types[{0}].members";

    /// <summary>Error code returned when a containingType/kind filter matches no outline rows.</summary>
    public const string FilterNoMatchCode = "OutlineFilterNoMatch";

    /// <summary>Type rows in source order, with members nested under their declaring type node.</summary>
    public static OutlineGroupResult Group(IReadOnlyList<OutlineDeclaration> entries)
    {
        throw new NotImplementedException(); // TODO implement (Step 8)
    }

    /// <summary>Applies containingType and kind filters (both AND); zero matches sets AvailableKinds non-null.</summary>
    public static OutlineGroupResult Filter(OutlineGroupResult grouped, string? containingType, string? kind)
    {
        throw new NotImplementedException(); // TODO implement (Step 8)
    }

    /// <summary>A filter without a dot matches the last type-chain segment; a dotted filter equals the chain or a dot-boundary suffix of it (ordinal).</summary>
    public static bool ContainerChainMatches(string typeChain, string filter)
    {
        throw new NotImplementedException(); // TODO implement (Step 8)
    }

    /// <summary>One path per type index that has members, built from TypesMembersPathTemplate.</summary>
    public static IReadOnlyList<string> PagingPaths(OutlineGroupResult grouped)
    {
        throw new NotImplementedException(); // TODO implement (Step 8)
    }
}

/// <summary>Grouped, optionally filtered outline; AvailableContainingTypes and AvailableKinds are set only when a filter matched nothing.</summary>
public sealed record OutlineGroupResult(string? Namespace, List<OutlineTypeItem> Types, List<string>? AvailableContainingTypes = null, List<string>? AvailableKinds = null);
