using System;
using System.Collections.Generic;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Turns declared-type usage facts and the project graph into placement verdicts and group summaries.</summary>
public static class TypePlacementPlanner
{
    /// <summary>Assigns each declared type a placement verdict relative to its declaring project.</summary>
    public static IReadOnlyList<TypePlacement> Plan(PlacementGraph graph, string declaringProject, IReadOnlyList<DeclaredTypeUsage> types, bool includeTests)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }

    /// <summary>Groups placement rows by verdict and candidate list, counting types in each group.</summary>
    public static IReadOnlyList<PlacementGroup> Summarize(IReadOnlyList<TypePlacement> rows)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }
}
