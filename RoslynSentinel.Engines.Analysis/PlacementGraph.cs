using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Project-level dependency view used to find the narrowest project that sees all consumers of a type.</summary>
public sealed class PlacementGraph
{
    private readonly Dictionary<string, HashSet<string>> _direct;
    private readonly HashSet<string> _known;
    private readonly Dictionary<string, HashSet<string>> _closureCache;

    /// <summary>Creates a graph from each project's direct project dependencies.</summary>
    public PlacementGraph(IReadOnlyDictionary<string, IReadOnlySet<string>> directDependencies)
    {
        _direct = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        _known = new HashSet<string>(StringComparer.Ordinal);
        _closureCache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var entry in directDependencies)
        {
            var copy = new HashSet<string>(entry.Value, StringComparer.Ordinal);
            _direct[entry.Key] = copy;
            _known.Add(entry.Key);
            foreach (var dependency in copy)
            {
                _known.Add(dependency);
            }
        }
    }

    /// <summary>Builds the graph from the project references of a loaded solution.</summary>
    public static PlacementGraph FromSolution(Solution solution)
    {
        var dependencyGraph = solution.GetProjectDependencyGraph();
        var directDependencies = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var project in solution.Projects)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dependencyId in dependencyGraph.GetProjectsThatThisProjectDirectlyDependsOn(project.Id))
            {
                var dependencyName = solution.GetProject(dependencyId)?.Name;
                if (dependencyName is not null)
                {
                    names.Add(dependencyName);
                }
            }

            directDependencies[project.Name] = names;
        }

        return new PlacementGraph(directDependencies);
    }

    /// <summary>True when fromProject can reference targetProject, directly or transitively.</summary>
    public bool Sees(string fromProject, string targetProject)
    {
        if (string.Equals(fromProject, targetProject, StringComparison.Ordinal))
        {
            return true;
        }

        if (!_known.Contains(fromProject))
        {
            return false;
        }

        return GetClosure(fromProject).Contains(targetProject);
    }

    /// <summary>Every project reachable from project over one or more dependency edges (memoised; cycle-safe).</summary>
    private HashSet<string> GetClosure(string project)
    {
        if (_closureCache.TryGetValue(project, out var cached))
        {
            return cached;
        }

        var reached = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        if (_direct.TryGetValue(project, out var directDependencies))
        {
            foreach (var dependency in directDependencies)
            {
                pending.Push(dependency);
            }
        }

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!reached.Add(current))
            {
                continue;
            }

            if (_direct.TryGetValue(current, out var next))
            {
                foreach (var dependency in next)
                {
                    if (!reached.Contains(dependency))
                    {
                        pending.Push(dependency);
                    }
                }
            }
        }

        _closureCache[project] = reached;
        return reached;
    }

    /// <summary>Returns the projects that see every consumer and are narrowest for the declaring project.</summary>
    public IReadOnlyList<string> Narrowest(IReadOnlyCollection<string> consumers, string? declaringProject)
    {
        var liveConsumers = new List<string>();
        foreach (var consumer in consumers)
        {
            if (_known.Contains(consumer))
            {
                liveConsumers.Add(consumer);
            }
        }

        if (liveConsumers.Count == 0)
        {
            return new List<string>();
        }

        var candidates = new List<string>();
        foreach (var project in _known)
        {
            if (declaringProject is not null && !Sees(project, declaringProject))
            {
                continue;
            }

            var seenByAll = true;
            foreach (var consumer in liveConsumers)
            {
                if (!Sees(consumer, project))
                {
                    seenByAll = false;
                    break;
                }
            }

            if (seenByAll)
            {
                candidates.Add(project);
            }
        }

        var result = new List<string>();
        foreach (var candidate in candidates)
        {
            var dominated = false;
            foreach (var other in candidates)
            {
                if (other != candidate && Sees(other, candidate))
                {
                    dominated = true;
                    break;
                }
            }

            if (!dominated)
            {
                result.Add(candidate);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }
}
