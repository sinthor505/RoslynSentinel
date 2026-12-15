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
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Advanced.Generation;

public class GenerationService
{
    private readonly CodeGenerationEngine _codeGenerationEngine;
    private readonly ApiGenerationEngine _apiGenerationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public GenerationService(
        CodeGenerationEngine codeGenerationEngine,
        ApiGenerationEngine apiGenerationEngine,
        MappingEngine mappingEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger,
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
    public object GenerateClassesFromJsonTool(
        ToolCallReason reason,
        [ExternalInputRequired(DataTag.Json)] string json,
        [ExternalInputRequired(DataTag.ClassName)] string rootClassName,
        [ExternalInputRequired(DataTag.Namespace)] string @namespace
        // RequestContext<CallToolRequestParams> requestParams = null,
        // CancellationToken cancellationToken = default
        )
    {
        var generated = _codeGenerationEngine.GenerateClassesFromJson(json, rootClassName, @namespace);
        return generated;
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<object> GenerateHttpClientTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [ExternalInputRequired(DataTag.ClassName)] string controllerName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        // Writes nothing; DocumentEditResult.FilePath states the resolved file (the result has no other-data list).
        FilePathWrapper resolvedFilePath = (await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken)).Path;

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
            throw new ResultErrorException(new ResultError(ToolErrorCode.NotFound, fileMiss));

        var result = await _apiGenerationEngine.GenerateHttpClientForControllerAsync(resolvedFilePath, controllerName, cancellationToken);
        return result;
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<object> GenerateDefaultConfigJsonTool(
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
            throw new ResultErrorException(new ResultError(ToolErrorCode.NotFound,
                "GenerateDefaultConfigJson: " + ProjectNotFoundDetail.Build(projectName, loadedProjects)));
        }

        var result = await _codeGenerationEngine.GenerateDefaultConfigJsonAsync(projectName, cancellationToken);
        return result.UpdatedText;
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<object> InterpolateStringSafeTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [Consumes(DataTag.LineBefore)] string? lineBefore = null,
        [Consumes(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        // Writes nothing; DocumentEditResult.FilePath states the resolved file (the result has no other-data list).
        FilePathWrapper resolvedFilePath = (await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken)).Path;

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
            throw new ResultErrorException(new ResultError(ToolErrorCode.NotFound, interpFileMiss));

        var result = await _codeGenerationEngine.InterpolateStringAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }
}
