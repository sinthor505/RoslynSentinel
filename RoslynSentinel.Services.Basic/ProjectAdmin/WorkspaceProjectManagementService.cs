using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.ProjectStructure;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Services.Basic.Docs;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

// SolutionItemFile, ProjectInfoEntry, ProjectFilesAndDependencies, SolutionItemsAllResult remain
// declared in WorkspaceTools.cs (their original declaration site) to avoid a CS0101
// collision - SolutionItemsAllResult in particular already exists in
// RoslynSentinel.Common/LargeResultHelper.cs, confirming it must not be re-declared here.
public record SolutionFileInfo(string Path, string Format);

/// <summary>
/// Plain DI-constructed implementation backing the project-management tools on WorkspaceTools. Methods return the
/// payload and throw on a refusal; WorkspaceTools builds the result envelope.
/// </summary>
// TODO: workspace-management slice into Services.Core/Tools.Core (needs a split of WorkspaceProjectManagementService; plan_services_core_tools_core_navigation Step B7)
public class WorkspaceProjectManagementService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly StructuralRefinementEngine _structuralRefinementEngine;
    private readonly ProjectSetupEngine _projectSetupEngine;
    private readonly ProjectStructureReader _projectStructureReader;
    private readonly ILogger _logger;
    private readonly Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? _restoreSolution;

    private readonly SolutionRestoreAdvisor _restoreAdvisor;

    private readonly IBackgroundReloadSource? _backgroundReloadSource;
    private readonly IEditAttributionLedgerProvider? _editAttributionLedgerProvider;

    private const int ListWorkspaceSolutionsMaxFilesWalked = 5000;

    /// <param name="restoreSolution">Seam for the restore that LoadSolution (forceReload, or unrestored projects) and CreateProject run; null = resolved at call time to <see cref="SolutionRestore.AmbientRestore"/> when a test assembly set one, else the real <see cref="SolutionRestore.RestoreAsync"/>. A test that needs the real restore passes <see cref="SolutionRestore.RestoreAsync"/> here.</param>
    public WorkspaceProjectManagementService(IWorkspaceManager workspaceManager, StructuralRefinementEngine structuralRefinementEngine, ILogger logger, ProjectSetupEngine projectSetupEngine,
        Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null,
        IBackgroundReloadSource? backgroundReloadSource = null, IEditAttributionLedgerProvider? editAttributionLedgerProvider = null, ProjectStructureReader? projectStructureReader = null)
    {
        _workspaceManager = workspaceManager;
        _structuralRefinementEngine = structuralRefinementEngine;
        _projectSetupEngine = projectSetupEngine;
        _projectStructureReader = projectStructureReader ?? new ProjectStructureReader(workspaceManager);
        _logger = logger;
        _restoreSolution = restoreSolution;
        _restoreAdvisor = new SolutionRestoreAdvisor(logger, restoreSolution);
        _backgroundReloadSource = backgroundReloadSource;
        _editAttributionLedgerProvider = editAttributionLedgerProvider;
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
                    dependencyGroups.Add(new ProjectFilesAndDependencies(project.Name, null, await _projectSetupEngine.GetProjectDependenciesAsync(project.Name, cancellationToken)));
                }

                return dependencyGroups;
            }

            var result = await _projectSetupEngine.GetProjectDependenciesAsync(projectName, cancellationToken);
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

                var dependencies = await _projectSetupEngine.GetProjectDependenciesAsync(project.Name, cancellationToken);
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

    public List<SolutionFileInfo> ListWorkspaceSolutions(ToolCallReason reason, string workspacePath, CancellationToken cancellationToken = default)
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
            return files;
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
                return new LoadSolutionResult($"Solution '{currentPath}' is already loaded - no changes made. Pass forceReload:true to discard in-memory state and re-open it from disk.")
                {
                    Facts = [new WorkspaceReloadHint(currentPath)]
                };
            }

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
        catch (Exception ex) when (ex is not SentinelException)
        {
            _logger.LogError(ex, "LoadSolution failed for '{SolutionPath}'", solutionPath);
            throw new OperationBlockedException(FailureCode.Exception, $"LoadSolution '{solutionPath}' failed unexpectedly ({ex.GetType().Name}): {WorkspaceReloadCause.Sanitize(ex.Message)} The server log holds the MSBuild errors.", ex)
            {
                Facts = [new WorkspaceReloadHint(SolutionRestoreAdvisor.ResolveSolutionPathForRestore(solutionPath, baseRepoDir) ?? solutionPath)]
            };
        }
    }

    public async Task<object> CreateProject(ToolCallReason reason, string projectName, string projectType = "console",
        CancellationToken cancellationToken = default)
    {
        var result = await _projectSetupEngine.CreateProjectAsync(projectName, projectType, cancellationToken);

        // The engine does not reload the workspace, so the earliest hook is right after it returns: the csproj exists on disk
        // and the new project is restored before anything loads it. A restore problem never fails the creation.
        var solutionDir = _workspaceManager.SolutionPath is { } slnPath ? Path.GetDirectoryName(slnPath) : null;
        var csprojPath = solutionDir is null ? null : Path.Combine(solutionDir, projectName, projectName + ".csproj");
        if (csprojPath is not null && File.Exists(csprojPath))
        {
            var (restoreNote, restoreTimedOut) = await this._restoreAdvisor.RunRestoreAsync(csprojPath, $"project '{projectName}'", null, cancellationToken);
            result = result with { Message = result.Message + restoreNote };
            if (restoreTimedOut)
            {
                result = result with { Facts = [.. result.Facts, new WorkspaceReloadHint(_workspaceManager.SolutionPath!)] };
            }
        }

        return result;
    }

    public async Task<object> SplitProjectByFolder(ToolCallReason reason, string sourceProjectName, string folderName,
        string targetProjectName, CancellationToken cancellationToken = default)
    {
        var result = await _projectSetupEngine.SplitProjectByFolderAsync(sourceProjectName, folderName, targetProjectName, cancellationToken);
        return result;
    }

    public async Task<List<ProjectFrameworkSummary>> ListProjectFrameworkTargets(ToolCallReason reason, CancellationToken cancellationToken = default)
    {
        var result = await _projectSetupEngine.GetProjectFrameworkSummaryAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Names each parameter combination DeleteUnusedSymbol cannot use when no resolution strategy was complete, so
    /// the agent can fix the call in one retry. Returns null when none applies (the caller keeps the generic message).
    /// </summary>
    private async Task<string?> DescribeMissingParameterAsync(FilePathWrapper filePathResolved, string projectName, string docCommentId, int line, int column, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (!string.IsNullOrEmpty(docCommentId) && string.IsNullOrEmpty(projectName))
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var declaringProjects = solution is null
                ? new List<string>()
                : solution.GetDocumentIdsWithFilePath(filePathResolved)
                    .Select(id => solution.GetProject(id.ProjectId)?.Name)
                    .OfType<string>().Distinct().ToList();
            var sentence = "projectName is required with docCommentId.";
            if (declaringProjects.Count == 1)
                sentence += $" The file declares in project '{declaringProjects[0]}'; retry with projectName: \"{declaringProjects[0]}\" and the same docCommentId.";
            else if (declaringProjects.Count > 1)
                sentence += $" The file declares in projects {string.Join(", ", declaringProjects.Select(p => $"'{p}'"))}; retry with projectName set to one of them and the same docCommentId.";
            problems.Add(sentence);
        }

        if (!string.IsNullOrEmpty(projectName) && string.IsNullOrEmpty(docCommentId))
            problems.Add("docCommentId is required with projectName (a project name alone does not identify a symbol). A symbol search returns the docCommentId; symbolName, or line and column, also identify the symbol.");

        if (line > 0 && column <= 0)
            problems.Add($"column is required with line (got line {line}, column {column}). Pass the 1-based column of the declaration, or use symbolName instead.");

        if (column > 0 && line <= 0)
            problems.Add($"line is required with column (got column {column}, line {line}). Pass the 1-based line of the declaration, or use symbolName instead.");

        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    public async Task<object> DeleteUnusedSymbol(ToolCallReason reason, string filePath,
        string projectName = "", string docCommentId = "", string? symbolName = null,
        string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null,
        int line = 0, int column = 0, CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        async Task<object> ApplyAndRespondAsync(DocumentEditResult result, string? resolutionNote = null)
        {
            var changes = new DocumentChangeSet
            {
                [filePathResolved] = result.UpdatedText
            };
            var apply = await _workspaceManager.ApplyProposedChangesAsync(changes, retryCount: 3, validateChanges: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
            if (apply.IsError)
            {
                if (WriteRefusal.TryMap("DeleteUnusedSymbol", apply, out var refusal, WriteRefusal.LedgerOf(_editAttributionLedgerProvider)))
                    throw WriteRefusal.ToException(refusal);
                throw new EditRefusedException(FailureCode.ValidationFailed, $"DeleteUnusedSymbol introduces new compiler errors - change not applied. Fix diagnostics and retry: {apply.ValidationResult!.Diagnostics.ToJson()}");
            }

            var changeId = Guid.NewGuid().ToString("n")[..8];
            await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "safe_delete_unused_symbol", apply, changeId, cancellationToken);
            // ApplyChangesResult has no ApplyOutcome, so From cannot take the change id: set it with 'with'.
            var deleteSummary = AppliedChangeSummary.From(new List<FileLineChange> { FileLineChange.Compute(filePathResolved, apply.PreImages != null && apply.PreImages.TryGetValue(filePathResolved, out var before) ? before : null, result.UpdatedText) }, apply.OtherData, [filePathResolved], $"Deleted unused symbol in {Path.GetFileName(filePathResolved)}.", dryRun: false) with { ChangeId = changeId };
            deleteSummary = writeTarget.WithFinding(deleteSummary);
            var deleteNotes = new[] { resolutionNote }.Concat(result.Warnings ?? []).Where(note => !string.IsNullOrEmpty(note));
            return deleteSummary with { OtherData = OtherDataItem.Merge(deleteSummary.OtherData, deleteNotes.Select(note => new OtherDataItem(OtherDataItem.Sources.DeleteUnusedSymbol, note!, FindingSeverity.Caution)).ToList()) };
        }

        if (!string.IsNullOrEmpty(docCommentId) && !string.IsNullOrEmpty(projectName))
        {
            // A miss throws NotFoundException with facts; the boundary reports the retry as a hint.
            SymbolResolution resolution = await _workspaceManager.Symbols.ResolveFromWireAsync(projectName, docCommentId, cancellationToken);
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, resolution.Symbol!, cancellationToken);
            return await ApplyAndRespondAsync(result, resolution.Note);
        }

        if (!string.IsNullOrEmpty(symbolName))
        {
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, symbolName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            return await ApplyAndRespondAsync(result);
        }

        if (line > 0 && column > 0)
        {
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, line, column, cancellationToken);
            return await ApplyAndRespondAsync(result);
        }

        throw new InvalidArgumentException(await DescribeMissingParameterAsync(filePathResolved, projectName, docCommentId, line, column, cancellationToken) ?? "DeleteUnusedSymbol requires one of: (projectName, docCommentId) for handle-based resolution, (symbolName, optionally with contextSnippet/lineBefore/lineAfter) for name-based resolution, or (line, column) for legacy line/column-based resolution.");
    }
}
