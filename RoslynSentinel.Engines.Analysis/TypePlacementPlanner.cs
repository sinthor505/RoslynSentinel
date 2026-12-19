using System;
using System.Collections.Generic;
using System.Linq;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Turns declared-type usage facts and the project graph into placement verdicts and group summaries.</summary>
public static class TypePlacementPlanner
{
    /// <summary>
    /// Assigns each declared type a placement verdict relative to its declaring project. Types are condensed
    /// into strongly connected components of the use graph (iterative Tarjan, so recursion depth is not a
    /// concern) and processed users before used; members of one component share placement and candidates.
    /// EffectiveConsumers and PinnedBy are component-level, ExternalConsumers and TestConsumers are the type's own.
    /// </summary>
    public static IReadOnlyList<TypePlacement> Plan(PlacementGraph graph, string declaringProject, IReadOnlyList<DeclaredTypeUsage> types, bool includeTests)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(declaringProject);
        ArgumentNullException.ThrowIfNull(types);

        // Ordinal-sorted, de-duplicated by name so node indices (and so all output) are deterministic.
        var nodes = new List<DeclaredTypeUsage>();
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var type in types.OrderBy(t => t.TypeName, StringComparer.Ordinal))
        {
            if (byName.TryAdd(type.TypeName, nodes.Count))
            {
                nodes.Add(type);
            }
        }

        var count = nodes.Count;

        // Edge user -> used for every UsedByTypes entry; self-edges and unknown names are ignored.
        var edgeSets = new SortedSet<int>[count];
        for (var i = 0; i < count; i++)
        {
            edgeSets[i] = new SortedSet<int>();
        }

        for (var used = 0; used < count; used++)
        {
            foreach (var userName in nodes[used].UsedByTypes)
            {
                if (byName.TryGetValue(userName, out var user) && user != used)
                {
                    edgeSets[user].Add(used);
                }
            }
        }

        var adjacency = new int[count][];
        for (var i = 0; i < count; i++)
        {
            adjacency[i] = edgeSets[i].ToArray();
        }

        var componentOf = new int[count];
        var components = CondenseComponents(adjacency, componentOf);

        var componentPlacement = new Placement[components.Count];
        var componentCandidates = new IReadOnlyList<string>[components.Count];
        var componentEffective = new IReadOnlyList<string>[components.Count];
        var componentPinnedBy = new IReadOnlyList<string>[components.Count];

        // Tarjan emits used components first; walking the list backwards visits users before used.
        for (var ci = components.Count - 1; ci >= 0; ci--)
        {
            var consumers = new HashSet<string>(StringComparer.Ordinal);
            var pinnedBy = new SortedSet<string>(StringComparer.Ordinal);
            var hasTestConsumers = false;

            foreach (var member in components[ci])
            {
                var node = nodes[member];
                consumers.UnionWith(node.ProductionConsumers);
                hasTestConsumers |= node.TestConsumers.Count > 0;
                if (includeTests)
                {
                    consumers.UnionWith(node.TestConsumers);
                }

                if (node.UsedByUnattributedCode)
                {
                    consumers.Add(declaringProject);
                }

                foreach (var userName in node.UsedByTypes)
                {
                    if (!byName.TryGetValue(userName, out var user))
                    {
                        continue;
                    }

                    var userComponent = componentOf[user];
                    if (userComponent == ci)
                    {
                        continue; // cycle members never pin each other
                    }

                    var userPlacement = componentPlacement[userComponent];
                    var pins = userPlacement is Placement.Stays or Placement.Unused or Placement.TestOnly
                        || nodes[user].PinsUsedTypes;
                    if (pins)
                    {
                        consumers.Add(declaringProject);
                        pinnedBy.Add(userName);
                    }
                    else
                    {
                        consumers.UnionWith(componentCandidates[userComponent]);
                    }
                }
            }

            var effective = consumers.OrderBy(c => c, StringComparer.Ordinal).ToArray();
            componentEffective[ci] = effective;
            componentPinnedBy[ci] = pinnedBy.ToArray();

            if (effective.Length == 0)
            {
                componentPlacement[ci] = hasTestConsumers && !includeTests ? Placement.TestOnly : Placement.Unused;
                componentCandidates[ci] = Array.Empty<string>();
                continue;
            }

            var candidates = graph.Narrowest(effective, declaringProject);
            if (candidates.Count == 0)
            {
                // Narrowest is empty only for empty input; fall back to the lower-risk reading.
                candidates = new[] { declaringProject };
            }

            componentCandidates[ci] = candidates.ToArray();
            componentPlacement[ci] = candidates is [var onlyCandidate] && string.Equals(onlyCandidate, declaringProject, StringComparison.Ordinal)
                ? Placement.Stays
                : Placement.Moves;
        }

        var rows = new List<TypePlacement>(count);
        for (var i = 0; i < count; i++)
        {
            var node = nodes[i];
            var ci = componentOf[i];
            rows.Add(new TypePlacement(
                node.TypeName,
                node.FilePath,
                node.Kind,
                componentPlacement[ci],
                componentCandidates[ci],
                node.ProductionConsumers.OrderBy(c => c, StringComparer.Ordinal).ToArray(),
                componentEffective[ci],
                componentPinnedBy[ci],
                node.TestConsumers.OrderBy(c => c, StringComparer.Ordinal).ToArray()));
        }

        rows.Sort(CompareRows);
        return rows;
    }

    /// <summary>Groups placement rows by verdict and candidate list, counting types in each group.</summary>
    public static IReadOnlyList<PlacementGroup> Summarize(IReadOnlyList<TypePlacement> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var counts = new Dictionary<(Placement Placement, string Key), (IReadOnlyList<string> Candidates, int Count)>();
        foreach (var row in rows)
        {
            var key = (row.Placement, CandidateKey(row.PlacementCandidates));
            counts[key] = counts.TryGetValue(key, out var existing)
                ? (existing.Candidates, existing.Count + 1)
                : (row.PlacementCandidates, 1);
        }

        return counts
            .OrderBy(g => PlacementRank(g.Key.Placement))
            .ThenBy(g => g.Key.Key, StringComparer.Ordinal)
            .Select(g => new PlacementGroup(g.Key.Placement, g.Value.Candidates, g.Value.Count))
            .ToArray();
    }

    /// <summary>Iterative Tarjan: fills componentOf and returns components in emission order (used before users).</summary>
    private static List<List<int>> CondenseComponents(int[][] adjacency, int[] componentOf)
    {
        var count = adjacency.Length;
        var index = new int[count];
        var low = new int[count];
        var onStack = new bool[count];
        Array.Fill(index, -1);

        var components = new List<List<int>>();
        var stack = new Stack<int>();
        var calls = new Stack<(int Node, int Edge)>();
        var counter = 0;

        for (var root = 0; root < count; root++)
        {
            if (index[root] != -1)
            {
                continue;
            }

            index[root] = low[root] = counter++;
            stack.Push(root);
            onStack[root] = true;
            calls.Push((root, 0));

            while (calls.Count > 0)
            {
                var (v, edge) = calls.Pop();
                if (edge < adjacency[v].Length)
                {
                    calls.Push((v, edge + 1));
                    var w = adjacency[v][edge];
                    if (index[w] == -1)
                    {
                        index[w] = low[w] = counter++;
                        stack.Push(w);
                        onStack[w] = true;
                        calls.Push((w, 0));
                    }
                    else if (onStack[w])
                    {
                        low[v] = Math.Min(low[v], index[w]);
                    }

                    continue;
                }

                if (low[v] == index[v])
                {
                    var members = new List<int>();
                    int popped;
                    do
                    {
                        popped = stack.Pop();
                        onStack[popped] = false;
                        componentOf[popped] = components.Count;
                        members.Add(popped);
                    }
                    while (popped != v);

                    members.Sort();
                    components.Add(members);
                }

                if (calls.Count > 0)
                {
                    var parent = calls.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[v]);
                }
            }
        }

        return components;
    }

    private static int CompareRows(TypePlacement left, TypePlacement right)
    {
        var byPlacement = PlacementRank(left.Placement).CompareTo(PlacementRank(right.Placement));
        if (byPlacement != 0)
        {
            return byPlacement;
        }

        var byCandidates = string.CompareOrdinal(CandidateKey(left.PlacementCandidates), CandidateKey(right.PlacementCandidates));
        return byCandidates != 0 ? byCandidates : string.CompareOrdinal(left.TypeName, right.TypeName);
    }

    private static string CandidateKey(IReadOnlyList<string> candidates) => string.Join(", ", candidates);

    private static int PlacementRank(Placement placement) => placement switch
    {
        Placement.Moves => 0,
        Placement.Stays => 1,
        Placement.Unused => 2,
        _ => 3
    };
}
