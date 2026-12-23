using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Services.Core.WorkspaceManagement;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

/// <summary>
/// Plain DI-constructed implementation backing the project-creation tools (CreateProject, SplitProjectByFolder) on
/// WorkspaceTools. Methods return the payload and throw on a refusal; WorkspaceTools builds the result envelope.
/// </summary>
public class ProjectManagementService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ProjectSetupEngine _projectSetupEngine;
    private readonly SolutionRestoreAdvisor _restoreAdvisor;

    /// <param name="restoreSolution">Seam for the restore that CreateProject runs; null = resolved at call time to the ambient restore when a test assembly set one, else the real restore.</param>
    public ProjectManagementService(IWorkspaceManager workspaceManager, ILogger logger, ProjectSetupEngine projectSetupEngine,
        Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null)
    {
        _workspaceManager = workspaceManager;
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
        }

        return result;
    }

    public async Task<object> SplitProjectByFolder(ToolCallReason reason, string sourceProjectName, string folderName,
        string targetProjectName, CancellationToken cancellationToken = default)
    {
        var result = await _projectSetupEngine.SplitProjectByFolderAsync(sourceProjectName, folderName, targetProjectName, cancellationToken);
        return result;
    }
}
