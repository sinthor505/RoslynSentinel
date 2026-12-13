using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tools.Advanced;

public class GenerationService
{
    private readonly CodeGenerationEngine _codeGenerationEngine;
    private readonly ApiGenerationEngine _apiGenerationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<GenerationTools> _logger;

    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public GenerationService(
        CodeGenerationEngine codeGenerationEngine,
        ApiGenerationEngine apiGenerationEngine,
        MappingEngine mappingEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger<GenerationTools> logger,
        ValidateAndApplyService validateAndApply,
        ActiveToolSurface? activeToolSurface = null)
    {
        _activeToolSurface = activeToolSurface;
        _codeGenerationEngine = codeGenerationEngine;
        _apiGenerationEngine = apiGenerationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    [Produces(DataTag.ResultOnly)]
    public SentinelCallToolResult<object> GenerateClassesFromJsonTool(
        ToolCallReason reason,
        [ExternalInputRequired(DataTag.Json)] string json,
        [ExternalInputRequired(DataTag.ClassName)] string rootClassName,
        [ExternalInputRequired(DataTag.Namespace)] string @namespace
        // RequestContext<CallToolRequestParams> requestParams = null,
        // CancellationToken cancellationToken = default
        )
    {
        try
        {
            var generated = _codeGenerationEngine.GenerateClassesFromJson(json, rootClassName, @namespace);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = generated
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GenerateClassesFromJson failed for rootClassName='{RootClassName}'", rootClassName);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GenerateClassesFromJson")
            };
        }
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<SentinelCallToolResult<object>> GenerateHttpClientTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [ExternalInputRequired(DataTag.ClassName)] string controllerName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        // TODO: write entry keyed by the wire path; should use WriteTargetResolver (plan_resolver_writing_tools Step 18)
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        string? fileMiss;
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var lookup = DocumentLookup.TryGetDocument(solution, resolvedFilePath);
            fileMiss = lookup.IsFound ? null : "GenerateHttpClient: " + lookup.Describe(_activeToolSurface is null ? null : _activeToolSurface.IsCallable);
        }
        catch (SolutionNotLoadedException)
        {
            fileMiss = $"GenerateHttpClient: No solution is loaded, so file '{Path.GetFileName(resolvedFilePath)}' could not be looked up. {ToolCallHint.Call("LoadSolution")} loads one.";
        }
        if (fileMiss is not null)
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound, fileMiss)
            };

        try
        {
            var result = await _apiGenerationEngine.GenerateHttpClientForControllerAsync(resolvedFilePath, controllerName, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GenerateHttpClient failed for '{ControllerName}' in '{FilePathWrapper}'", controllerName, resolvedFilePath);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GenerateHttpClient")
            };
        }
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<SentinelCallToolResult<object>> GenerateDefaultConfigJsonTool(
        ToolCallReason reason,
        [Consumes(DataTag.ProjectName, required: true)] string projectName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        bool projectExists;
        List<string> loadedProjects;
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            projectExists = solution.Projects
                .Any(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
            loadedProjects = solution.Projects
                .Select(p => p.Name).ToList();
        }
        catch (SolutionNotLoadedException)
        {
            projectExists = false;
            loadedProjects = [];
        }
        if (!projectExists)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound,
                    "GenerateDefaultConfigJson: " + ProjectNotFoundDetail.Build(projectName, loadedProjects))
            };
        }

        try
        {
            var result = await _codeGenerationEngine.GenerateDefaultConfigJsonAsync(projectName, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result.UpdatedText
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GenerateDefaultConfigJson failed for project '{ProjectName}'", projectName);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GenerateDefaultConfigJson")
            };
        }
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<SentinelCallToolResult<object>> InterpolateStringSafeTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [Consumes(DataTag.LineBefore)] string? lineBefore = null,
        [Consumes(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        // TODO: write entry keyed by the wire path; should use WriteTargetResolver (plan_resolver_writing_tools Step 18)
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        string? interpFileMiss;
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var lookup = DocumentLookup.TryGetDocument(solution, resolvedFilePath);
            interpFileMiss = lookup.IsFound ? null : "InterpolateStringSafe: " + lookup.Describe(_activeToolSurface is null ? null : _activeToolSurface.IsCallable);
        }
        catch (SolutionNotLoadedException)
        {
            interpFileMiss = $"InterpolateStringSafe: No solution is loaded, so file '{Path.GetFileName(resolvedFilePath)}' could not be looked up. {ToolCallHint.Call("LoadSolution")} loads one.";
        }
        if (interpFileMiss is not null)
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound, interpFileMiss)
            };

        try
        {
            var result = await _codeGenerationEngine.InterpolateStringAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "InterpolateStringSafe failed in '{FilePathWrapper}'", resolvedFilePath);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "InterpolateStringSafe")
            };
        }
    }
}
