using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Advanced.Generation;

public class GenerationService
{
    private readonly CodeGenerationEngine _codeGenerationEngine;
    private readonly ApiGenerationEngine _apiGenerationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    public GenerationService(
        CodeGenerationEngine codeGenerationEngine,
        ApiGenerationEngine apiGenerationEngine,
        MappingEngine mappingEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger,
        ValidateAndApplyService validateAndApply)
    {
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

        // With no solution loaded this throws SolutionNotLoadedException, whose shared message names the next step.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        DocumentLookup.RequireDocument(solution, resolvedFilePath);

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
        var solution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);
        bool projectExists = false;
        List<string> loadedProjects = [];
        if (solution is not null)
        {
            projectExists = solution.Projects
                .Any(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
            loadedProjects = solution.Projects
                .Select(p => p.Name).ToList();
        }
        if (!projectExists)
        {
            throw new NotFoundException("GenerateDefaultConfigJson: " + ProjectNotFoundDetail.Build(projectName, loadedProjects), MissingTargetKinds.Project);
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

        // With no solution loaded this throws SolutionNotLoadedException, whose shared message names the next step.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        DocumentLookup.RequireDocument(solution, resolvedFilePath);

        var result = await _codeGenerationEngine.InterpolateStringAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }
}
