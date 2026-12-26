using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Records content-hash baselines for project, solution and build-config files; shared by the load and both reload variants.</summary>
internal sealed class StructuralBaselineRecorder(WorkspaceKernel kernel, FileBaseline fileBaseline, ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly ILogger _logger = logger;

    // Baselines the content hash of the given solution's project files and of the solution file(s), so
    // the hash gate suppresses timestamp-only touches of them. Called after a load (PopulateKnownFileHashes)
    // and before a debounce-driven .csproj/.sln reload swaps in its new CurrentSolution. Does not clear or
    // re-hash tracked documents. Hash only (no BOM/EOL): nothing writes these through the document path.
    private void RecordStructuralFileHashes(WorkspaceWriteScope scope, Solution solution)
    {
        foreach (var structuralFilePath in StructuralPaths(solution))
        {
            if (!_kernel.FileSystem.FileExists(structuralFilePath))
            {
                continue;
            }

            try
            {
                _fileBaseline.RecordHash(new FilePathWrapper(structuralFilePath), WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(structuralFilePath)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write (or unreadable) -> leave unhashed (keeps flagging, the old behavior).
            }
        }
    }

    // A reload that failed because a project file did not load keeps the old workspace, whose baseline hashes are the
    // previous good file content. Without re-baselining, restoring exactly that content is hash-confirmed as a no-op
    // by AcceptWatcherEvent, no reload runs, and the sticky failure never clears. Re-hash the project and solution
    // files as they are on disk now (the broken content), so any later edit - including a revert - triggers the
    // reload that clears it. Called from the debounce handler's catch (must not throw).
    internal void RebaselineStructuralFileHashesAfterProjectLoadFailure(WorkspaceWriteScope scope)
    {
        try
        {
            if (_kernel.Solution is { } solution)
            {
                RecordStructuralFileHashes(scope, solution);
            }
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Re-baselining project file hashes after a failed reload did not complete.");
            }
        }
    }

    // Reads what the already-known files hold before an MSBuild open reads them: the loaded solution's documents, project and
    // solution files (only when it is the solution being opened), the solution path itself, and extraPaths (the changes that
    // triggered the reload, for their build-config files). Lock-free: the solution snapshot is immutable and the baseline concurrent.
    internal IReadOnlyDictionary<FilePathWrapper, PreOpenFileState> CaptureBeforeOpen(string solutionPath, IEnumerable<string> extraPaths)
    {
        var paths = extraPaths.Where(WorkspaceStaleText.IsBuildConfigFile).Append(solutionPath);
        if (_kernel.Solution is { } solution
            && (_kernel.SolutionPath is null || SolutionPathResolver.IsSameSolutionFile(_kernel.SolutionPath, solutionPath)))
        {
            paths = paths.Concat(DocumentPaths(solution)).Concat(StructuralPaths(solution));
        }

        var files = new Dictionary<FilePathWrapper, PreOpenFileState>();
        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path) || !_kernel.FileSystem.FileExists(path))
            {
                continue;
            }

            try
            {
                var key = new FilePathWrapper(path);
                _fileBaseline.TryGetHash(key, out var recorded);
                files[key] = new PreOpenFileState(
                    WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(path)),
                    _kernel.FileSystem.HasUtf8Bom(path),
                    recorded);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write -> not captured; the swap leaves or reads its baseline.
            }
        }

        return files;
    }

    // Records the baseline of a solution about to be swapped in. A file captured before the open keeps that content's hash, so
    // an edit made while MSBuild was reading is still seen as a change. replaceAll (explicit load) drops every earlier entry;
    // a reload only overlays, and leaves an entry a write or fold updated during the open. includeStructural false leaves the
    // project, solution and build-config entries as they are (a newer open failed on them).
    // Hash and BOM for documents; hash only for the others (nothing writes those through the document path).
    internal void RecordLoadedFileHashes(WorkspaceWriteScope scope, Solution solution, OpenTicket ticket, bool replaceAll, bool includeStructural)
    {
        if (replaceAll)
        {
            _fileBaseline.Clear();
        }

        foreach (var path in DocumentPaths(solution))
        {
            RecordLoadedFile(path, ticket, replaceAll, withBom: true);
        }

        if (!includeStructural)
        {
            return;
        }

        // The watcher also reports .csproj/.sln/.slnx, which are not documents: without a baseline a timestamp-only touch of
        // them was flagged as external drift. Build-config files are only known once they have changed.
        var structural = StructuralPaths(solution)
            .Concat(ticket.Files.Keys.Select(k => k.Absolute).Where(WorkspaceStaleText.IsBuildConfigFile));
        foreach (var path in structural)
        {
            RecordLoadedFile(path, ticket, replaceAll, withBom: false);
        }
    }

    private void RecordLoadedFile(string path, OpenTicket ticket, bool replaceAll, bool withBom)
    {
        var key = new FilePathWrapper(path);
        var hasRecorded = _fileBaseline.TryGetHash(key, out var recorded);
        if (ticket.Files.TryGetValue(key, out var before))
        {
            if (replaceAll || recorded == before.BaselineHash)
            {
                _fileBaseline.RecordHash(key, before.DiskHash);
                if (withBom)
                {
                    _fileBaseline.RecordBom(key, before.HasBom);
                }
            }

            return;
        }

        // Not known before the open. A reload keeps an existing entry: overwriting it could hide an edit not yet reported.
        if ((!replaceAll && hasRecorded) || !_kernel.FileSystem.FileExists(path))
        {
            return;
        }

        try
        {
            _fileBaseline.RecordHash(key, WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(path)));
            if (withBom)
            {
                _fileBaseline.RecordBom(key, _kernel.FileSystem.HasUtf8Bom(path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked/mid-write (or unreadable) -> leave unhashed; the next write or watcher event that touches it populates it.
        }
    }

    private static IEnumerable<string> DocumentPaths(Solution solution)
        => solution.Projects.SelectMany(p => p.Documents).Select(d => d.FilePath!).Where(p => !string.IsNullOrEmpty(p));

    private IEnumerable<string> StructuralPaths(Solution solution)
        => solution.Projects.Select(p => p.FilePath!)
            .Append(_kernel.SolutionPath!)
            .Append(solution.FilePath!)
            .Where(p => !string.IsNullOrEmpty(p));
}
