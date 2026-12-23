using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// The typed project-cycle refusal of MoveFile (plan M.2): matches the analyzer's reference rows to each cyclic edge and builds the
/// <see cref="MoveSetCycleRefusedException"/> with every blocker as a row and, for a pin, the subset retry.
/// </summary>
internal static class MoveFileCycleRefusal
{
    /// <summary>
    /// The rows behind <paramref name="edge"/>: a row matches when its two ends, each taken as its project after the move (a requested file counts by its
    /// destination project, any other file by its own project), equal the edge's from and to projects.
    /// </summary>
    internal static IReadOnlyList<MoveSetReference> RowsFor(NeededProjectEdge edge, IReadOnlyList<MoveSetReference> references, IReadOnlyList<PlannedFileMove> moves)
    {
        var destinationOf = moves
            .Where(m => m.DestinationProjectName is not null)
            .ToDictionary(m => m.Source.Absolute, m => m.DestinationProjectName!, StringComparer.OrdinalIgnoreCase);
        string PostMove(string file, string project) => destinationOf.TryGetValue(file, out var destination) ? destination : project;

        return references
            .Where(r => string.Equals(PostMove(r.FromFile, r.FromProject), edge.FromProject, StringComparison.Ordinal)
                && string.Equals(PostMove(r.ToFile, r.ToProject), edge.ToProject, StringComparison.Ordinal))
            .ToList();
    }

    /// <summary>
    /// The refusal for the cyclic edges. A pin (no row comes from a requested file) with one source and one destination project carries the retry
    /// with movableSubsetOnly; a moved file's own need carries a concrete block reason and no retry.
    /// </summary>
    internal static MoveSetCycleRefusedException Refusal(
        string movesText, IReadOnlyList<(NeededProjectEdge Edge, IReadOnlyList<MoveSetReference> Rows)> cycles, IReadOnlyList<PlannedFileMove> moves, string? solutionRoot)
    {
        var rows = cycles.SelectMany(c => c.Rows).ToList();
        var edgeText = string.Join("; ", cycles.Select(c => $"'{c.Edge.FromProject}' would need a ProjectReference to '{c.Edge.ToProject}', which already depends on '{c.Edge.FromProject}'"));
        var countText = $"{rows.Count} reference(s) in {rows.Select(r => r.FromFile).Distinct(StringComparer.OrdinalIgnoreCase).Count()} file(s)";
        var blockers = rows
            .OrderBy(r => r.FromRequested ? r.FromFile : r.ToFile, StringComparer.Ordinal)
            .ThenBy(r => r.FromRequested ? r.ToFile : r.FromFile, StringComparer.Ordinal)
            .ThenBy(r => r.Line)
            .Select(r => ToBlocker(r, solutionRoot))
            .ToList();

        var crossProject = moves
            .Where(m => string.Equals(Path.GetExtension(m.Source.Absolute), ".cs", StringComparison.OrdinalIgnoreCase)
                && m.SourceProjectName is not null && m.DestinationProjectName is not null
                && !string.Equals(m.SourceProjectName, m.DestinationProjectName, StringComparison.Ordinal))
            .ToList();
        var oneProjectPair = crossProject.Select(m => m.SourceProjectName).Distinct(StringComparer.Ordinal).Count() == 1
            && crossProject.Select(m => m.DestinationProjectName).Distinct(StringComparer.Ordinal).Count() == 1;

        var prefix = $"MoveFile: moving {movesText} cannot get the references it needs: {edgeText} ({countText}).";
        var ownNeeds = cycles.SelectMany(c => c.Rows.Where(r => r.FromRequested).Select(r => (c.Edge, Row: r))).ToList();
        if (ownNeeds.Count > 0)
        {
            var (needed, ownNeed) = ownNeeds[0];
            return new MoveSetCycleRefusedException(
                $"{prefix} Block reason: moved file '{Relative(ownNeed.FromFile, solutionRoot)}' uses type '{ownNeed.TypeName}' of project '{needed.ToProject}', which it cannot reference after the move. Nothing was moved. Options: move the files that use each other into one project, or move a different set.",
                blockers);
        }

        if (rows.Count > 0 && oneProjectPair)
        {
            return new MoveSetCycleRefusedException(
                $"{prefix} Each row is a file that stays and uses a moved file. Nothing was moved. Options: {MoveFileParameterNames.MovableSubsetOnly} true moves the files nothing outside the set still uses and lists the others in leftBehind; or move the files that use each other into one project.",
                blockers)
            {
                Facts = [new RetryInputsHint(new Dictionary<string, string> { [MoveFileParameterNames.MovableSubsetOnly] = "true" }, [])]
            };
        }

        return new MoveSetCycleRefusedException(
            $"{prefix} Nothing was moved. Options: move the files that use each other into one project, or move a different set; {MoveFileParameterNames.MovableSubsetOnly} applies to one source and one destination project, so one MoveFile call per pair of projects.",
            blockers);
    }

    private static MoveBlocker ToBlocker(MoveSetReference row, string? solutionRoot) => row.FromRequested
        ? new MoveBlocker(MoveBlockerKind.Needs, Relative(row.FromFile, solutionRoot), Relative(row.ToFile, solutionRoot), row.TypeName, row.Line)
        : new MoveBlocker(row.TypeIsInternal ? MoveBlockerKind.InternalAccess : MoveBlockerKind.ReferencedFrom, Relative(row.ToFile, solutionRoot), Relative(row.FromFile, solutionRoot), row.TypeName, row.Line);

    private static string Relative(string path, string? solutionRoot) => EditEffectNames.DisplayPath(path, solutionRoot);
}
