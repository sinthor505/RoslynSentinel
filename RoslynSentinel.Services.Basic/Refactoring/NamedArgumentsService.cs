using Microsoft.Extensions.Logging;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Converts positional call arguments to named arguments (<c>M(1, 2)</c> -> <c>M(a: 1, b: 2)</c>)
/// across a solution, project or file, or for the calls of one method/constructor. Semantic, so
/// params methods, expression trees, delegate invokes and generated code are skipped. Edits go
/// through the compile gate before applying.
/// </summary>
public class NamedArgumentsService
{
    private const int DefaultMinParameters = 2;

    private readonly NamedArgumentsEngine _engine;
    private readonly ValidationEngine _validationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    public NamedArgumentsService(
        NamedArgumentsEngine engine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger,
        ValidateAndApplyService validateAndApply)
    {
        _engine = engine;
        _validationEngine = validationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _validateAndApply = validateAndApply;
    }

    public async Task<SentinelCallToolResult<object>> NamedArgumentsTool(
        ToolCallReason reason,
        NamedArgumentsScope scope,
        string? scopeName,
        string? targetSymbol,
        int? minParameters,
        bool literalArgumentsOnly,
        SemanticReplaceMode mode,
        CancellationToken cancellationToken = default)
    {
        if (scope == NamedArgumentsScope.solution && !string.IsNullOrWhiteSpace(scopeName))
        {
            return InvalidArgument("scopeName must be omitted when scope is solution. Pass scope: project or file to use a scopeName.");
        }

        if (scope != NamedArgumentsScope.solution && string.IsNullOrWhiteSpace(scopeName))
        {
            return InvalidArgument($"scopeName is required when scope is {scope}. " +
                (scope == NamedArgumentsScope.project ? "Pass the project name, e.g. RoslynSentinel.Common." : "Pass the file path."));
        }

        if (minParameters is < 1)
        {
            return InvalidArgument("minParameters must be 1 or greater.");
        }

        string? resolvedScopeName = scopeName;
        if (scope == NamedArgumentsScope.file)
        {
            // TODO: write entry keyed by the wire path; should use WriteTargetResolver (plan_resolver_writing_tools Step 18)
            resolvedScopeName = _workspaceManager.ResolveFromWire(scopeName!);
        }

        var options = new NamedArgumentsOptions(
            MinParameters: minParameters ?? (string.IsNullOrWhiteSpace(targetSymbol) ? DefaultMinParameters : 1),
            LiteralArgumentsOnly: literalArgumentsOnly);

        var outcome = await _engine.ConvertAsync(
            scope,
            resolvedScopeName,
            string.IsNullOrWhiteSpace(targetSymbol) ? null : targetSymbol,
            options,
            cancellationToken);

        if (outcome.Error is not null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = outcome.Error
            };
        }

        var files = outcome.Files
            .Select(f => new { file = f.FilePath, callSites = f.CallSites, arguments = f.Arguments })
            .ToList();
        var totalCallSites = outcome.Files.Sum(f => f.CallSites);
        var totalArguments = outcome.Files.Sum(f => f.Arguments);

        if (mode == SemanticReplaceMode.preview)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new
                {
                    mode = "preview",
                    filesAffected = files.Count,
                    totalCallSites,
                    totalArguments,
                    files
                }
            };
        }

        if (outcome.Changes.Count == 0)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new
                {
                    mode = "apply",
                    message = "Nothing to convert: no positional call arguments matched the scope and filters.",
                    filesChanged = 0
                }
            };
        }

        var applyOutcome = await _validateAndApply.ValidateAndApplyAsync(
            _validationEngine,
            _workspaceManager,
            _logger,
            outcome.Changes,
            "NamedArguments",
            dryRun: false,
            returnDiff: false,
            cancellationToken: cancellationToken);

        if (applyOutcome.Error is not null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = applyOutcome.Error
            };
        }

        return new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new
            {
                mode = "apply",
                changeId = applyOutcome.ChangeId,
                filesChanged = outcome.Changes.Count,
                totalCallSites,
                totalArguments,
                files
            }
        };
    }

    private static SentinelCallToolResult<object> InvalidArgument(string message) =>
        new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"NamedArguments: {message}")
        };
}
