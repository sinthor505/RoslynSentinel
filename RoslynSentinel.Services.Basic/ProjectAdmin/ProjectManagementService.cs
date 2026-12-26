using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

/// <summary>
/// Plain DI-constructed implementation backing the project-creation tools (CreateProject, SplitProjectByFolder) on
/// WorkspaceTools. Methods return the payload and throw on a refusal; WorkspaceTools builds the result envelope.
/// </summary>
public class ProjectManagementService
{
    private readonly IWorkspaceManager _workspaceManager;

    private readonly ILogger _logger;

    private readonly ProjectSetupEngine _projectSetupEngine;
    private readonly SolutionRestoreAdvisor _restoreAdvisor;

    /// <param name="restoreSolution">Seam for the restore that CreateProject runs; null = resolved at call time to the ambient restore when a test assembly set one, else the real restore.</param>
    public ProjectManagementService(IWorkspaceManager workspaceManager, ILogger logger, ProjectSetupEngine projectSetupEngine,
        Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
        _projectSetupEngine = projectSetupEngine;
        _restoreAdvisor = new SolutionRestoreAdvisor(logger, restoreSolution);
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

            result = await ReloadWithNewProjectAsync(result, projectName, csprojPath, cancellationToken);
        }

        return result;
    }

    // The files were written by child processes and registered as own writes, so the watcher does not reliably reload for
    // them: without this the new project is missing from the loaded solution. The creation is already on disk, so a reload
    // problem is stated on the result and never thrown.
    private async Task<ProjectEditResult> ReloadWithNewProjectAsync(ProjectEditResult result, string projectName, string csprojPath,
        CancellationToken cancellationToken)
    {
        var slnPath = _workspaceManager.SolutionPath!;
        string? problem;
        try
        {
            await _workspaceManager.LoadSolutionAsync(slnPath, cancellationToken);
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var loaded = solution.Projects.Any(p => string.Equals(p.FilePath, csprojPath, StringComparison.OrdinalIgnoreCase));
            problem = loaded ? null : "The solution was reloaded, but the loaded solution has no such project.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Solution reload after creating project {ProjectName} failed.", projectName);
            problem = $"The solution reload failed: {WorkspaceReloadCause.Sanitize(ex)}";
        }

        if (problem is null)
        {
            return result with { Message = result.Message + $" The solution was reloaded and includes project '{projectName}'." };
        }

        IEnumerable<WorkspaceReloadHint> hint = result.Facts.OfType<WorkspaceReloadHint>().Any() ? [] : [new WorkspaceReloadHint(slnPath)];
        return result with
        {
            Message = result.Message + $" Project '{projectName}' is on disk but not in the loaded solution. {problem}",
            Facts = [.. result.Facts, .. hint]
        };
    }

    public async Task<object> SplitProjectByFolder(ToolCallReason reason, string sourceProjectName, string folderName,
        string targetProjectName, CancellationToken cancellationToken = default)
    {
        var result = await _projectSetupEngine.SplitProjectByFolderAsync(sourceProjectName, folderName, targetProjectName, cancellationToken);
        return result;
    }
}
