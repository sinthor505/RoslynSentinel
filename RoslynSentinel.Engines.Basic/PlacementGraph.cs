using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Project-level dependency view used to find the narrowest project that sees all consumers of a type.</summary>
public sealed class PlacementGraph
{
    /// <summary>Creates a graph from each project's direct project dependencies.</summary>
    public PlacementGraph(IReadOnlyDictionary<string, IReadOnlySet<string>> directDependencies)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Builds the graph from the project references of a loaded solution.</summary>
    public static PlacementGraph FromSolution(Solution solution)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>True when fromProject can reference targetProject, directly or transitively.</summary>
    public bool Sees(string fromProject, string targetProject)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Returns the projects that see every consumer and are narrowest for the declaring project.</summary>
    public IReadOnlyList<string> Narrowest(IReadOnlyCollection<string> consumers, string? declaringProject)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }
}
