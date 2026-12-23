using Microsoft.CodeAnalysis;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// The movableSubsetOnly step of MoveFile (plan M.3, M.6): expands and checks the request, runs the edge analysis once, plans the movable subset
/// and rewrites the request to the files that move. The caller then runs the normal route on the rewritten request.
/// </summary>
internal static class MoveFileSubsetStep
{
    /// <summary>
    /// Plans the subset for <paramref name="pairs"/> and replaces the list's content with the pairs of the files that move. Returns null (the list is untouched)
    /// when the request expands to no C# move, so the normal route reports it. The left-behind paths of the result are solution-relative.
    /// </summary>
    internal static async Task<MoveSetSubsetPlan?> PlanAsync(
        List<FileMovePair> pairs, Solution solution, bool addProjectReferences, MoveFileNamespaceHandling namespaceHandling, string? solutionRoot, CancellationToken cancellationToken)
    {
        var expanded = await MoveSetPlanner.ExpandAndCheckAsync(new MoveSetRequest(pairs), cancellationToken);
        var plan = await MoveSetPlanner.CheckProjectsAndCollectFactsAsync(expanded, solution, cancellationToken);
        var csharpMoves = plan.Moves.Where(m => string.Equals(Path.GetExtension(m.Source.Absolute), ".cs", StringComparison.OrdinalIgnoreCase)).ToList();
        if (csharpMoves.Count == 0)
        {
            return null;
        }

        var sources = csharpMoves.Select(m => m.SourceProjectName ?? "(no loaded project)").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var destinations = csharpMoves.Select(m => m.DestinationProjectName ?? "(no loaded project)").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (sources is not [var sourceProject] || destinations is not [var destinationProject])
        {
            throw new InvalidArgumentException($"MoveFile: {MoveFileParameterNames.MovableSubsetOnly} moves files from one source project to one destination project; this set has source project(s) {Quoted(sources)} and destination project(s) {Quoted(destinations)}. Options: one MoveFile call per pair of source and destination project. Nothing was moved.");
        }

        if (string.Equals(sourceProject, destinationProject, StringComparison.Ordinal))
        {
            throw new InvalidArgumentException($"MoveFile: {MoveFileParameterNames.MovableSubsetOnly} applies to moves between two projects; these files stay in project '{sourceProject}'. Nothing was moved.")
            {
                Facts = [new RetryInputsHint(new Dictionary<string, string>(), [MoveFileParameterNames.MovableSubsetOnly])]
            };
        }

        if (!addProjectReferences)
        {
            throw new InvalidArgumentException($"MoveFile: {MoveFileParameterNames.MovableSubsetOnly} adds the project references the moved files need from '{destinationProject}', which needs {MoveFileParameterNames.AddProjectReferences} true. Nothing was moved.")
            {
                Facts = [new RetryInputsHint(new Dictionary<string, string> { [MoveFileParameterNames.AddProjectReferences] = "true" }, [])]
            };
        }

        if (namespaceHandling == MoveFileNamespaceHandling.copyAndObsolete)
        {
            throw new InvalidArgumentException($"MoveFile: {MoveFileParameterNames.MovableSubsetOnly} does not apply to namespaceHandling '{namespaceHandling}', which moves one file and keeps the original. Nothing was moved.")
            {
                Facts = [new RetryInputsHint(new Dictionary<string, string> { [MoveFileParameterNames.NamespaceHandling] = nameof(MoveFileNamespaceHandling.update) }, [])]
            };
        }

        var analysis = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(plan, solution, cancellationToken);
        var destination = ProjectLookup.FindProject(solution, destinationProject)!;
        var cyclic = solution.GetProjectDependencyGraph().GetProjectsThatTransitivelyDependOnThisProject(destination.Id)
            .Select(id => solution.GetProject(id)!.Name)
            .ToHashSet(StringComparer.Ordinal);
        var sees = await ProjectsSeeingAsync(solution, destination, analysis.References, sourceProject, cancellationToken);

        var requested = plan.Moves.Select(m => m.Source.Absolute).ToList();
        var subset = MoveSetSubsetPlanner.Plan(new MoveSetSubsetInput(requested, sourceProject, destinationProject, sees, cyclic, analysis.References));
        var leftBehind = subset.LeftBehind
            .Select(l => l with { File = RelativeOf(l.File, solutionRoot), Blockers = l.Blockers.Select(b => Display(b, solutionRoot)).ToList() })
            .ToList();
        if (subset.MovedFiles.Count == 0)
        {
            throw new MoveSetCycleRefusedException(
                $"MoveFile: no file of the set can move from '{sourceProject}' to '{destinationProject}': each of the {leftBehind.Count} file(s) is needed by a file that stays, or needs a file whose project depends on '{destinationProject}'. The rows list the blockers. Nothing was moved.",
                leftBehind.SelectMany(l => l.Blockers).ToList());
        }

        if (leftBehind.Count > 0)
        {
            var rebuilt = RebuildPairs(pairs, plan.Moves, new HashSet<string>(subset.MovedFiles, StringComparer.OrdinalIgnoreCase));
            pairs.Clear();
            pairs.AddRange(rebuilt);
        }

        return subset with { LeftBehind = leftBehind };
    }

    // The projects among those the rows touch that see the destination: the destination itself, a project with a direct ProjectReference to it, or one whose compilation
    // references its assembly (the analyzer's own visibility test).
    private static async Task<HashSet<string>> ProjectsSeeingAsync(
        Solution solution, Project destination, IReadOnlyList<MoveSetReference> rows, string sourceProject, CancellationToken cancellationToken)
    {
        var destinationAssembly = MoveSetEdgeAnalyzer.ReceiverAssemblyName(destination);
        var sees = new HashSet<string>(StringComparer.Ordinal) { destination.Name };
        var names = rows.SelectMany(r => new[] { r.FromProject, r.ToProject }).Append(sourceProject).Distinct(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (ProjectLookup.FindProject(solution, name) is not { } project)
            {
                continue;
            }

            if (project.ProjectReferences.Any(r => r.ProjectId == destination.Id)
                || (await project.GetCompilationAsync(cancellationToken))?.ReferencedAssemblyNames.Any(a => string.Equals(a.Name, destinationAssembly, StringComparison.Ordinal)) == true)
            {
                sees.Add(name);
            }
        }

        return sees;
    }

    // The request for the files that move: a pair is kept as given when everything it expands to moves (a folder pair keeps its emptied-folder handling), else the
    // pair is replaced by one file pair per moved file.
    private static List<FileMovePair> RebuildPairs(IReadOnlyList<FileMovePair> pairs, IReadOnlyList<PlannedFileMove> moves, HashSet<string> moved)
    {
        var rebuilt = new List<FileMovePair>();
        foreach (var pair in pairs)
        {
            var folderPrefix = pair.SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var covered = Directory.Exists(pair.SourcePath)
                ? moves.Where(m => m.Source.Absolute.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase)).ToList()
                : moves.Where(m => string.Equals(m.Source.Absolute, pair.SourcePath, StringComparison.OrdinalIgnoreCase)).ToList();
            if (covered.All(m => moved.Contains(m.Source.Absolute)))
            {
                rebuilt.Add(pair);
                continue;
            }

            rebuilt.AddRange(covered
                .Where(m => moved.Contains(m.Source.Absolute))
                .Select(m => new FileMovePair { SourcePath = m.Source.Absolute, DestinationPath = m.Destination.Absolute }));
        }

        return rebuilt;
    }

    private static string Quoted(IReadOnlyList<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));

    private static string RelativeOf(string path, string? solutionRoot) => EditEffectNames.DisplayPath(path, solutionRoot);

    private static MoveBlocker Display(MoveBlocker blocker, string? solutionRoot)
        => blocker with { MovedFile = RelativeOf(blocker.MovedFile, solutionRoot), OtherFile = RelativeOf(blocker.OtherFile, solutionRoot) };
}
