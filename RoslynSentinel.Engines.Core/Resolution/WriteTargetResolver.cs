using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// The path a write tool should act on, and the finding that says how it was reached: <see cref="Finding"/> is
/// null when the requested path was used as given, else the <see cref="OtherDataItem.Sources.FileResolved"/> finding.
/// </summary>
public sealed record WriteTargetPath(FilePathWrapper Path, OtherDataItem? Finding)
{
    /// <summary>
    /// <paramref name="result"/> unchanged when <see cref="Finding"/> is null, else a copy with the finding appended
    /// to its other-data list.
    /// </summary>
    public TResult WithFinding<TResult>(TResult result) where TResult : IOtherDataResult
        => Finding is null ? result : (TResult)result.WithOtherData([Finding]);
}

/// <summary>
/// Resolves the wire path of a write target the way the read tools do: a bare file name that is the only loaded
/// file with that name continues with that file, and says so in a finding. Every other case returns the path
/// exactly as <c>ResolveFromWire</c> built it, so the engines keep reporting their own errors.
/// </summary>
public static class WriteTargetResolver
{
    public static async Task<WriteTargetPath> ResolveAsync(IWorkspaceManager workspace, string? wirePath, CancellationToken ct)
    {
        var requested = workspace.ResolveFromWire(wirePath);
        if (string.IsNullOrEmpty(wirePath))
        {
            return new WriteTargetPath(requested, null);
        }

        var solution = await workspace.TryGetSolutionAsync(ReadSource.Committed, ct);
        if (solution is null)
        {
            return new WriteTargetPath(requested, null);
        }

        // TODO: an ambiguous bare name passed on as a string loses Relative, so the engine reports NotFound, not Ambiguous
        // Ambiguous means the name matches several files (the engine reports that itself). Found at the requested
        // path itself is an exact hit. Found at another path is the lookup's own bare-name rule: ResolveFromWire
        // puts a bare name directly under the solution root, so the lookup reports the unique real file as Found
        // while the requested path does not exist. That case and NotFound both continue to the bare-name check.
        var lookup = await workspace.GetDocumentAsync(requested, ReadSource.Committed, ct);
        if (lookup.Status == DocumentLookupStatus.Ambiguous
            || (lookup.Status == DocumentLookupStatus.Found
                && PathComparison.Comparer.Equals(lookup.Document?.FilePath, requested.Absolute)))
        {
            return new WriteTargetPath(requested, null);
        }

        var bare = DocumentLookup.TryResolveUniqueBareName(solution, wirePath);
        if (bare is null)
        {
            return new WriteTargetPath(requested, null);
        }

        return new WriteTargetPath(workspace.ResolveFromWire(bare.Path), OtherDataItem.FileResolved(wirePath, bare.Path));
    }
}
