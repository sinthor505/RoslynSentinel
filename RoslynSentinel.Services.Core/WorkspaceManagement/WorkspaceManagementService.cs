using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.ProjectStructure;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Docs;
using RoslynSentinel.Services.Core.Vocabulary;

namespace RoslynSentinel.Services.Core.WorkspaceManagement;

// SolutionItemFile, ProjectInfoEntry, ProjectFilesAndDependencies, SolutionItemsAllResult remain
// declared in WorkspaceTools.cs (their original declaration site) to avoid a CS0101
// collision - SolutionItemsAllResult in particular already exists in
// RoslynSentinel.Common/Paging/LargeResultHelper.cs, confirming it must not be re-declared here.
public record SolutionFileInfo(string Path, string Format);

/// <summary>
/// Plain DI-constructed implementation backing the project-management tools on WorkspaceTools. Methods return the
/// payload and throw on a refusal; WorkspaceTools builds the result envelope.
/// </summary>
public class WorkspaceManagementService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ProjectStructureReader _projectStructureReader;
    private readonly ILogger _logger;

    private readonly SolutionRestoreAdvisor _restoreAdvisor;

    private readonly IBackgroundReloadSource? _backgroundReloadSource;

    private const int ListWorkspaceSolutionsMaxFilesWalked = 5000;

    /// <param name="restoreSolution">Seam for the restore that LoadSolution (forceReload, or unrestored projects) and CreateProject run; null = resolved at call time to <see cref="SolutionRestore.AmbientRestore"/> when a test assembly set one, else the real <see cref="SolutionRestore.RestoreAsync"/>. A test that needs the real restore passes <see cref="SolutionRestore.RestoreAsync"/> here.</param>
    public WorkspaceManagementService(IWorkspaceManager workspaceManager, ILogger logger, Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null, IBackgroundReloadSource? backgroundReloadSource = null,
        ProjectStructureReader? projectStructureReader = null)
    {
        _workspaceManager = workspaceManager;
        _projectStructureReader = projectStructureReader ?? new ProjectStructureReader(workspaceManager);
        _logger = logger;
        _restoreAdvisor = new SolutionRestoreAdvisor(logger, restoreSolution);
        _backgroundReloadSource = backgroundReloadSource;
    }

    public async Task<object> ListSolutionItems(ToolCallReason reason, SolutionItemsKind kind,
        string? projectName = null, CancellationToken cancellationToken = default)
    {
        if (kind == SolutionItemsKind.projects)
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var projectInfos = solution.Projects.Select(p => new ProjectInfoEntry(p.Name, p.FilePath)).ToList();
            return projectInfos;
        }

        if (kind == SolutionItemsKind.solutionItems)
        {
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            if (solutionRoot is null)
            {
                throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Plain);
            }

            var items = _workspaceManager.GetSolutionFolderItems().Select(i => new SolutionItemFile(new FilePathWrapper(Path.GetFullPath(Path.Combine(solutionRoot, i.RelativePath)), solutionRoot), i.SolutionFolder)).ToList();
            return items;
        }

        if (kind == SolutionItemsKind.files)
        {
            if (string.IsNullOrEmpty(projectName))
            {
                // projectName omitted: every project's files, one group per project (the kind=all group shape, no dependencies).
                var wholeSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var fileGroups = wholeSolution.Projects.Select(p => new ProjectFilesAndDependencies(p.Name, SourceFilesOf(p), null)).ToList();
                return fileGroups;
            }

            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true);
            if (project == null)
            {
                // hint-ok: the prefix names the call that failed, it does not suggest a call
                throw new NotFoundException("ListSolutionItems(kind: files): " + ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList()), MissingTargetKinds.Project);
            }

            var sep = Path.DirectorySeparatorChar;
            var files = project.Documents.Select(d => d.FilePath ?? d.Name).Where(p => !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) && !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)).ToList();
            return files;
        }

        if (kind == SolutionItemsKind.dependencies)
        {
            if (string.IsNullOrEmpty(projectName))
            {
                // projectName omitted: every project's dependencies, one group per project (the kind=all group shape, no files).
                var wholeSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var dependencyGroups = new List<ProjectFilesAndDependencies>();
                foreach (var project in wholeSolution.Projects)
                {
                    dependencyGroups.Add(new ProjectFilesAndDependencies(project.Name, null, await _projectStructureReader.GetProjectDependenciesAsync(project.Name, cancellationToken)));
                }

                return dependencyGroups;
            }

            var result = await _projectStructureReader.GetProjectDependenciesAsync(projectName, cancellationToken);
            return result;
        }

        if (kind == SolutionItemsKind.all)
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var solutionRoot = _workspaceManager.GetSolutionRoot();

            var projectInfos = solution.Projects.Select(p => new ProjectInfoEntry(p.Name, p.FilePath)).ToList();

            var solutionItems = new List<SolutionItemFile>();
            if (solutionRoot is not null)
            {
                solutionItems = _workspaceManager.GetSolutionFolderItems()
                    .Select(i => new SolutionItemFile(new FilePathWrapper(Path.GetFullPath(Path.Combine(solutionRoot, i.RelativePath)), solutionRoot), i.SolutionFolder))
                    .ToList();
            }

            var sep = Path.DirectorySeparatorChar;
            var projectDetails = new List<ProjectFilesAndDependencies>();
            foreach (var project in solution.Projects)
            {
                var filesByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var document in project.Documents)
                {
                    var path = document.FilePath ?? document.Name;
                    if (path.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) ||
                        path.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    filesByPath[path] = path;
                }

                var dependencies = await _projectStructureReader.GetProjectDependenciesAsync(project.Name, cancellationToken);
                projectDetails.Add(new ProjectFilesAndDependencies(project.Name, filesByPath.Values.ToList(), dependencies));
            }

            var combined = new SolutionItemsAllResult(projectInfos, solutionItems, projectDetails);
            return combined;
        }

        throw new InvalidArgumentException($"Unknown kind '{kind}'. Valid values: {string.Join(", ", Enum.GetNames<SolutionItemsKind>())}.")
        {
            Facts = [new SolutionItemsHint()]
        };
    }

    // A project's documents without the obj/bin build output, each path once.
    private static List<string> SourceFilesOf(Project project)
    {
        var sep = Path.DirectorySeparatorChar;
        return project.Documents.Select(d => d.FilePath ?? d.Name)
            .Where(p => !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) && !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public WorkspaceSolutionsResult ListWorkspaceSolutions(ToolCallReason reason, string workspacePath, CancellationToken cancellationToken = default)
    {
        workspacePath = FilePathWrapper.NormalizeWirePath(workspacePath);
        if (!Directory.Exists(workspacePath))
        {
            var notDirectoryMessage = $"workspacePath '{workspacePath}' is not an existing directory" + (File.Exists(workspacePath) ? " ('" + workspacePath + "' is a file)." : " (nothing exists at that path).");
            if (File.Exists(workspacePath))
                throw new InvalidArgumentException(notDirectoryMessage);
            throw new NotFoundException(notDirectoryMessage, MissingTargetKinds.Directory);
        }

        var fullWorkspacePath = Path.GetFullPath(workspacePath);
        var pathRoot = Path.GetPathRoot(fullWorkspacePath);
        if (!string.IsNullOrEmpty(pathRoot) && string.Equals(
                fullWorkspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                pathRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidArgumentException($"workspacePath '{workspacePath}' resolves to the drive root '{pathRoot}'. Pass a real project/repo directory instead - scanning an entire drive is not supported.");
        }

        {
            var files = new List<SolutionFileInfo>();
            foreach (var pattern in new[] { "*.sln", "*.slnx" })
            {
                foreach (var path in Directory.EnumerateFiles(fullWorkspacePath, pattern, SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    files.Add(new SolutionFileInfo(Path: path, Format: Path.GetExtension(path).TrimStart('.').ToLowerInvariant()));
                    if (files.Count > ListWorkspaceSolutionsMaxFilesWalked)
                    {
                        throw new InvalidArgumentException($"workspacePath '{workspacePath}' contains more than {ListWorkspaceSolutionsMaxFilesWalked} matching files - this looks like too broad a root. Pass a narrower project/repo directory instead.");
                    }
                }
            }

            files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return new WorkspaceSolutionsResult(files);
        }
    }

    private bool IsAlreadyLoadedPath(string solutionPath, out string? currentPath)
    {
        currentPath = _workspaceManager.GetSolutionRoot() != null ? _workspaceManager.SolutionPath : null;
        if (currentPath == null || !Path.IsPathRooted(solutionPath))
        {
            return false;
        }

        return string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(solutionPath), StringComparison.OrdinalIgnoreCase);
    }

    private static readonly (string Dir, string DocType)[] ProjectDocSubdirs = [("plans", "plan"), ("handoffs", "handoff"), ("completed", "completed_work"), ("documentation", "documentation"),];

    // The text of the post-load facts and the facts a layer above renders into calls.
    private (string Text, List<IEngineHint> Facts) BuildPostLoadHint(string solutionRoot, string solutionPath, IReadOnlyList<string> projectFilePaths)
    {
        var parts = new List<string>();
        var facts = new List<IEngineHint>();
        var solutionItems = _workspaceManager.GetSolutionFolderItems();
        if (solutionItems.Count > 0)
        {
            parts.Add($"{solutionItems.Count} file(s) attached via Solution Folders in the .sln belong to no project, so a code search does not see them.");
            facts.Add(new SolutionItemsHint());
        }

        var docsRoot = Path.Combine(solutionRoot, "docs");
        foreach (var (dir, docType) in ProjectDocSubdirs)
        {
            var fullDir = Path.Combine(docsRoot, dir);
            if (!Directory.Exists(fullDir))
            {
                continue;
            }

            var count = Directory.GetFiles(fullDir).Length;
            if (count > 0)
            {
                parts.Add($"docs/{dir}/ has {count} file(s).");
                facts.Add(new ProjectDocListHint(docType));
            }
        }

        var unrestored = SolutionRestoreAdvisor.BuildUnrestoredHint(SolutionRestoreAdvisor.FindUnadvisedUnrestoredProjects(projectFilePaths, SolutionRestoreAdvisor.AdvisedRestoreStates));
        if (unrestored.Length > 0)
        {
            parts.Add(unrestored);
            facts.Add(new WorkspaceReloadHint(solutionPath));
        }

        return (parts.Count > 0 ? " " + string.Join(" ", parts) : "", facts);
    }

    // Where a solution search starts after a failed load: the path's own directory when it exists, else the current one;
    // null for a drive root, which a solution listing refuses.
    private static string? SearchDirectoryFor(string solutionPath)
    {
        var parent = Path.IsPathRooted(solutionPath) ? Path.GetDirectoryName(Path.GetFullPath(solutionPath)) : null;
        var directory = parent is not null && Directory.Exists(parent) ? parent : Directory.GetCurrentDirectory();
        return Path.GetDirectoryName(directory) is null ? null : directory;
    }

    public async Task<object> LoadSolution(ToolCallReason reason, string solutionPath, string? baseRepoDir = null,
        bool forceReload = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default)
    {
        // True when a usable solution other than the requested one is loaded: it stays loaded if this load fails, so the
        // failure offers no reload of the requested file (it would fail the same way).
        var otherSolutionLoaded = false;
        try
        {
            if (timeoutSeconds < 1 || timeoutSeconds > 3600)
            {
                // The retry is the caller's own call with only timeoutSeconds changed, so it forces nothing they did not ask for.
                throw new InvalidArgumentException($"LoadSolution: timeoutSeconds must be between 1 and 3600 (default 30); got {timeoutSeconds}.")
                {
                    Facts = [new RetryInputsHint(new Dictionary<string, string> { ["timeoutSeconds"] = "30" }, [])]
                };
            }
            var timeout = TimeSpan.FromSeconds(timeoutSeconds);
            if (_workspaceManager.SolutionLoadStatus == SolutionLoadStatus.Loading
                && await _workspaceManager.WaitForLoadAsync(timeout, cancellationToken) == SolutionLoadStatus.Loading)
            {
                throw new SolutionLoadTimeoutException("LoadSolution timed out: " + SolutionNotLoadedMessage.LoadWaitTimedOutFor(_backgroundReloadSource, timeout)) { Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.WaitTimedOut)] };
            }
            var wasAlreadyLoaded = IsAlreadyLoadedPath(solutionPath, out var currentPath);
            if (!forceReload && wasAlreadyLoaded)
            {
                // The loaded solution may predate its restore (a restore that failed or never ran), so say which state it is in.
                var loadedProjects = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken))?.Projects
                    .Select(p => p.FilePath).OfType<string>().ToList() ?? new List<string>();
                return new LoadSolutionResult($"Solution '{currentPath}' is already loaded - no changes made.", SolutionRestoreAdvisor.BuildStillUnrestoredFindings(loadedProjects, currentPath ?? solutionPath)?.ToList())
                {
                    Facts = [new WorkspaceReloadHint(currentPath)]
                };
            }

            otherSolutionLoaded = _workspaceManager.SolutionLoadStatus == SolutionLoadStatus.Loaded
                && !IsAlreadyLoadedPath(SolutionRestoreAdvisor.ResolveSolutionPathForRestore(solutionPath, baseRepoDir) ?? solutionPath, out var loadedBefore)
                && loadedBefore is not null;

            // A project added since the last load (or a fresh checkout) has no obj/project.assets.json; Build restores into a
            // throwaway path, so only an explicit restore here lets the load see it. Restore time is not part of the load
            // timeout (the restore has its own). A restore problem never blocks the load.
            var (restoreSkipped, restoreNote, restoreTimedOut) = await this._restoreAdvisor.RestoreBeforeLoadAsync(solutionPath, baseRepoDir, forceReload, cancellationToken);
            await _workspaceManager.LoadSolutionAsync(solutionPath, baseRepoDir, timeout, cancellationToken);
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            if (solutionRoot != null)
            {
                var projectFilePaths = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken))?.Projects
                    .Select(p => p.FilePath).OfType<string>().ToList() ?? new List<string>();
                var isReload = forceReload && wasAlreadyLoaded;
                var verb = isReload ? "reloaded" : "loaded";
                var reloadNote = isReload
                    ? " In-memory analysis state was discarded and rebuilt from what's on disk now - any edits made by tools since the last load are reflected; anything else is unaffected."
                    : "";
                // Read before BuildPostLoadHint, which records the flagged states as advised.
                var reportCount = restoreSkipped || SolutionRestoreAdvisor.AnalyzeRestoreState(projectFilePaths)
                    .Any(f => SolutionRestoreAdvisor.AdvisedRestoreStates.TryGetValue(f.Path, out var advised) && advised == f.State);
                var loadedPath = _workspaceManager.SolutionPath ?? solutionPath;
                var (postLoadText, facts) = BuildPostLoadHint(solutionRoot, loadedPath, projectFilePaths);
                if (restoreTimedOut)
                {
                    facts.Add(new WorkspaceReloadHint(loadedPath));
                }

                return new LoadSolutionResult($"Solution {verb}: {solutionPath}.{reloadNote}{restoreNote}{postLoadText}", (reportCount ? SolutionRestoreAdvisor.BuildStillUnrestoredFindings(projectFilePaths, loadedPath) : null)?.ToList())
                {
                    Facts = facts.Distinct().ToList()
                };
            }
            else
            {
                throw new System.Diagnostics.UnreachableException($"LoadSolution failed: Workspace root is null after loading '{solutionPath}'.");
            }
        }
        catch (NotFoundException ex)
        {
            // A resolver miss already says where to search; a load failure of the manager does not.
            var facts = ex.Facts.OfType<SolutionSearchHint>().Any()
                ? ex.Facts
                : [.. ex.Facts, new SolutionSearchHint(SearchDirectoryFor(solutionPath))];
            throw new NotFoundException($"LoadSolution '{solutionPath}' {ex.Message}", ex.MissingTargetKind, ex.MissingTargetName, ex.Snippet, ex.Candidates, innerException: ex) { Facts = facts };
        }
        catch (SolutionLoadFailedException ex)
        {
            throw new SolutionLoadFailedException($"LoadSolution '{solutionPath}' {ex.Message}", ex)
            {
                Facts = otherSolutionLoaded
                    ? ex.Facts
                    : [.. ex.Facts, new WorkspaceReloadHint(SolutionRestoreAdvisor.ResolveSolutionPathForRestore(solutionPath, baseRepoDir) ?? solutionPath)]
            };
        }
        catch (Exception ex) when (ex is not SentinelException)
        {
            _logger.LogError(ex, "LoadSolution failed for '{SolutionPath}'", solutionPath);
            throw new OperationBlockedException(FailureCode.Exception, $"LoadSolution '{solutionPath}' failed unexpectedly ({ex.GetType().Name}): {WorkspaceReloadCause.Sanitize(ex.Message)} The server log holds the MSBuild errors.", ex)
            {
                Facts = otherSolutionLoaded
                    ? []
                    : [new WorkspaceReloadHint(SolutionRestoreAdvisor.ResolveSolutionPathForRestore(solutionPath, baseRepoDir) ?? solutionPath)]
            };
        }
    }

    public async Task<ProjectFrameworkTargetsResult> ListProjectFrameworkTargets(ToolCallReason reason, CancellationToken cancellationToken = default)
    {
        var projects = await _projectStructureReader.GetProjectFrameworkSummaryAsync(cancellationToken);
        return new ProjectFrameworkTargetsResult(projects);
    }
}
