using System.ComponentModel;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.ProjectStructure;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// MCP surface for the workspace-management tools (AnalyzerRules, ListSolutionItems, ListWorkspaceSolutions,
/// LoadSolution, GetWorkspaceHealth, ListProjectFrameworkTargets). Holds the [McpServerTool] attributes and
/// delegates to <see cref="WorkspaceManagementService"/> and <see cref="WorkspaceHealthMiscService"/>.
/// </summary>
[McpServerToolType]
public class WorkspaceManagementTools
{
    private readonly WorkspaceManagementService _workspaceManagement;
    private readonly WorkspaceHealthMiscService _healthMisc;

    public WorkspaceManagementTools(WorkspaceManagementService workspaceManagement, WorkspaceHealthMiscService healthMisc)
    {
        _workspaceManagement = workspaceManagement;
        _healthMisc = healthMisc;
    }

    [McpServerTool(Name = "AnalyzerRules")]
    [Produces(DataTag.Report)]
    [Description("Queries or updates analyzer rules that produce findings.")]
    public Task<object> AnalyzerRulesTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("list: all rules with category, description and enabled state. get: rules named in names. update: batch-updates rules in enabled.")]
        AnalyzerRulesAction action,
        [Description("Required for action=get: rule names to look up.")]
        List<string>? names = null,
        [Description("Required for action=update: [{Key, Value}] pairs to apply (Key = rule name, Value = true to enable). Rule names come from action=list.")]
        List<KeyValuePair<string, bool>>? enabled = null,
        [Description("Test-only: delay before acting.")]
        int delaySeconds = 0,
        CancellationToken cancellationToken = default)
        => _healthMisc.AnalyzerRules(reason, action, names, enabled, delaySeconds, cancellationToken);

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "ListSolutionItems", ReadOnly = true)]
    [Produces(DataTag.FileList)]
    [Produces(DataTag.ProjectList)]
    [Produces(DataTag.DependencyList)]
    [Description("Lists projects, files, dependencies, or solution-folder items in the loaded solution.")]
    public Task<object> ListSolutionItemsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("files/dependencies: of projectName, or of every project when omitted. projects/solutionItems: list every project or solution-folder item (solutionItems aren't searchable via Search). all: everything in one call.")]
        [ExternalInputRequired(DataTag.Scope)] SolutionItemsKind kind,
        [Description("kind=files/dependencies: limit to this project (omit for all projects).")]
        [Consumes(DataTag.ProjectName)] string? projectName = null,
        CancellationToken cancellationToken = default)
        => _workspaceManagement.ListSolutionItems(reason, kind, projectName, cancellationToken);

    [McpServerTool(Name = "ListWorkspaceSolutions", ReadOnly = true)]
    [Produces(DataTag.FileList)]
    [Produces(DataTag.SolutionList)]
    [Description("Lists .sln/.slnx files under a directory, for use with LoadSolution.")]
    public WorkspaceSolutionsResult ListWorkspaceSolutionsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("A real project/repo directory, not a drive root.")] string workspacePath,
        CancellationToken cancellationToken = default)
        => _workspaceManagement.ListWorkspaceSolutions(reason, workspacePath, cancellationToken);

    // current directory, --base-repo-dir (if set), or the server's install directory.
    [McpServerTool(Name = "LoadSolution")]
    [Produces(DataTag.ResultOnly)]
    [Description("Loads a .NET solution into memory; required before any tool that needs a loaded solution. Absolute paths work; for a relative path omit baseRepoDir. A load already in progress (for example the start-up auto-load) is awaited, not repeated.")]
    public Task<object> LoadSolutionTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SolutionFilepath, required: true)] string solutionPath,
        [ToolOption(ToolOptionTag.RepoDirectory)][Description("Base directory for a relative solutionPath. Must exist on this host - omit rather than guess.")] string? baseRepoDir = null,
        [Description("true = discard in-memory state and reload from disk even if this solution is already loaded. Default false: no-op when already loaded.")] bool forceReload = false,
        [Description("Seconds to wait (1-3600, default 30) for a load in progress or one this call starts; a load this call starts is cancelled on expiry and the error names timeoutSeconds.")] int timeoutSeconds = 30,
        CancellationToken cancellationToken = default)
        => _workspaceManagement.LoadSolution(reason, solutionPath, baseRepoDir, forceReload, timeoutSeconds, cancellationToken);

    // ── 8. GetWorkspaceHealthTool ─────────────────────────────────────────────────
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetWorkspaceHealth", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Reports live workspace/solution health: loaded state, project/document counts, and staleness.")]
    public Task<WorkspaceHealthReport> GetWorkspaceHealthTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        CancellationToken cancellationToken = default)
        => _healthMisc.GetWorkspaceHealth(reason, cancellationToken);

    [McpServerTool(Name = "ListProjectFrameworkTargets", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns each project's TargetFramework value.")]
    public Task<ProjectFrameworkTargetsResult> ListProjectFrameworkTargetsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        CancellationToken cancellationToken = default)
        => _workspaceManagement.ListProjectFrameworkTargets(reason, cancellationToken);
}
