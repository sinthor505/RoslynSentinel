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

    // Rebuilds the hash and BOM baseline wholesale from CurrentSolution's just-loaded documents. Must fully
    // reset (clear then repopulate), not merge, so a hash left over from a previous load can never
    // survive a reload and be compared against unrelated new content -> the same "stale state
    // survives reload" shape ClearExternalFileChanges already guards against for the drift list.
    internal void PopulateKnownFileHashes(WorkspaceWriteScope scope)
    {
        _fileBaseline.Clear();
        if (_kernel.Solution is not { } solution)
        {
            return;
        }

        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (document.FilePath is null || !_kernel.FileSystem.FileExists(document.FilePath))
            {
                continue;
            }

            try
            {
                var content = _kernel.FileSystem.ReadAllTextShared(document.FilePath);
                var filePath = new FilePathWrapper(document.FilePath);
                _fileBaseline.RecordHash(filePath, WorkspaceFileContent.ComputeContentHash(content));
                // Detect whether the file has a UTF-8 BOM by checking the first three bytes.
                _fileBaseline.RecordBom(filePath, _kernel.FileSystem.HasUtf8Bom(document.FilePath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write (or unreadable) during load -> leave unhashed; the next write or watcher event
                // that touches this path will populate it then.
            }
        }

        // The watcher also reports .csproj/.sln/.slnx, which are not documents and so were never
        // baselined above: a timestamp-only touch of them was flagged as external drift.
        RecordStructuralFileHashes(scope, solution);
    }

    // Baselines the content hash of the given solution's project files and of the solution file(s), so
    // the hash gate suppresses timestamp-only touches of them. Called after a load (PopulateKnownFileHashes)
    // and before a debounce-driven .csproj/.sln reload swaps in its new CurrentSolution. Does not clear or
    // re-hash tracked documents. Hash only (no BOM/EOL): nothing writes these through the document path.
    internal void RecordStructuralFileHashes(WorkspaceWriteScope scope, Solution solution)
    {
        var structuralFilePaths = solution.Projects.Select(p => p.FilePath)
            .Append(_kernel.SolutionPath)
            .Append(solution.FilePath);
        foreach (var structuralFilePath in structuralFilePaths)
        {
            if (string.IsNullOrEmpty(structuralFilePath) || !_kernel.FileSystem.FileExists(structuralFilePath))
            {
                continue;
            }

            try
            {
                _fileBaseline.RecordHash(new FilePathWrapper(structuralFilePath), WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(structuralFilePath)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write (or unreadable) during load -> leave unhashed (keeps flagging, the old behavior).
            }
        }
    }

    // Baselines the content hash of the .props/.targets files that triggered a full reload, so a later timestamp-only touch of one
    // is hash-confirmed as a no-op instead of reloading again. Not part of RecordStructuralFileHashes: the build-config files a
    // project imports are not known without evaluating it, so they are baselined lazily, once they have changed. Called with
    // Never throws on IO errors.
    internal void RecordBuildConfigFileHashes(WorkspaceWriteScope scope, IEnumerable<string> changedPaths)
    {
        foreach (var path in changedPaths)
        {
            if (!WorkspaceStaleText.IsBuildConfigFile(path) || !_kernel.FileSystem.FileExists(path))
            {
                continue;
            }

            try
            {
                _fileBaseline.RecordHash(new FilePathWrapper(path), WorkspaceFileContent.ComputeContentHash(_kernel.FileSystem.ReadAllTextShared(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write -> leave unhashed (keeps flagging, the old behavior).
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
}
