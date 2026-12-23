using System;
using System.Collections.Generic;
using System.Linq;

namespace RoslynSentinel.Engines.Basic.MemberMove;

/// <summary>
/// Picks the largest subset of a move set that nothing outside the subset still needs (movableSubsetOnly). Pure: the project sets and the reference rows
/// are fixed inputs, so dropping a file only moves row ends outside the subset; violations only grow and the fixed point is unique.
/// Rule (a): a file is dropped when a row into it comes from a file outside the subset whose project cannot see the destination project, or whose type is internal
/// and whose project is not the destination. Rule (b): a file is dropped when a row from it goes to a file outside the subset whose project depends on the destination project.
/// </summary>
public static class MoveSetSubsetPlanner
{
    private const int MaxBlockersPerFile = 5;

    /// <summary>Plans the subset; the moved files keep request order, the left-behind files are ordered by path.</summary>
    public static MoveSetSubsetPlan Plan(MoveSetSubsetInput input)
    {
        var moved = new HashSet<string>(input.RequestedFiles, StringComparer.OrdinalIgnoreCase);
        var rowsInto = input.References.ToLookup(r => r.ToFile, StringComparer.OrdinalIgnoreCase);
        var rowsFrom = input.References.Where(r => r.FromRequested).ToLookup(r => r.FromFile, StringComparer.OrdinalIgnoreCase);

        bool changed;
        do
        {
            changed = false;
            foreach (var file in input.RequestedFiles)
            {
                if (moved.Contains(file) && BlockersOf(file, moved, rowsInto, rowsFrom, input).Any())
                {
                    moved.Remove(file);
                    changed = true;
                }
            }
        }
        while (changed);

        var movedFiles = input.RequestedFiles.Where(moved.Contains).ToList();
        var leftBehind = input.RequestedFiles
            .Where(file => !moved.Contains(file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .Select(file =>
            {
                var blockers = BlockersOf(file, moved, rowsInto, rowsFrom, input)
                    .OrderBy(b => b.OtherFile, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(b => b.Line)
                    .ToList();
                return new MoveLeftBehind(file, blockers.Count, blockers.Take(MaxBlockersPerFile).ToList());
            })
            .ToList();
        return new MoveSetSubsetPlan(movedFiles, leftBehind);
    }

    private static IEnumerable<MoveBlocker> BlockersOf(
        string file,
        HashSet<string> moved,
        ILookup<string, MoveSetReference> rowsInto,
        ILookup<string, MoveSetReference> rowsFrom,
        MoveSetSubsetInput input)
    {
        foreach (var row in rowsInto[file])
        {
            // A reference inside the file itself is no blocker (it matters once the file is dropped).
            if (moved.Contains(row.FromFile) || string.Equals(row.FromFile, file, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // A requested file outside the subset stays in the source project.
            var project = row.FromRequested ? input.SourceProject : row.FromProject;
            if (!input.SeesDestination.Contains(project))
            {
                yield return new MoveBlocker(MoveBlockerKind.ReferencedFrom, file, row.FromFile, row.TypeName, row.Line);
            }
            else if (row.TypeIsInternal && !string.Equals(project, input.DestinationProject, StringComparison.Ordinal))
            {
                yield return new MoveBlocker(MoveBlockerKind.InternalAccess, file, row.FromFile, row.TypeName, row.Line);
            }
        }

        foreach (var row in rowsFrom[file])
        {
            if (moved.Contains(row.ToFile) || string.Equals(row.ToFile, file, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var project = row.ToRequested ? input.SourceProject : row.ToProject;
            if (input.CyclicWithDestination.Contains(project))
            {
                yield return new MoveBlocker(MoveBlockerKind.Needs, file, row.ToFile, row.TypeName, row.Line);
            }
        }
    }
}
