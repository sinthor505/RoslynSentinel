using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Converts positional call arguments to named arguments (<c>M(1, 2)</c> -> <c>M(a: 1, b: 2)</c>)
/// across a solution, project or file, or for the calls of one method/constructor. Semantic, so
/// params methods, expression trees, delegate invokes and generated code are skipped. Edits go
/// through the compile gate before applying.
/// </summary>
[McpServerToolType]
public class NamedArgumentsTools
{
    private readonly NamedArgumentsService _namedArgumentsService;
    private readonly ValidateAndApplyService _validateAndApply;
    private readonly ILogger<NamedArgumentsTools> _logger;

    public NamedArgumentsTools(
        NamedArgumentsEngine engine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger<NamedArgumentsTools> logger,
        ValidateAndApplyService validateAndApply)
    {
        _validateAndApply = validateAndApply;
        _logger = logger;
        _namedArgumentsService = new NamedArgumentsService(engine, validationEngine, workspaceManager, logger, validateAndApply);
    }

    [McpServerTool(Name = "NamedArguments")]
    [Produces(DataTag.ChangeId)]
    [Description("Convert positional call arguments to named arguments (M(1, 2) -> M(a: 1, b: 2)) using the compiler's binding, " +
        "for method calls, constructor calls (new T(..), new(..), : base(..)/: this(..)) and attribute constructor arguments. " +
        "scope: solution (every project), project (scopeName = project name) or file (scopeName = file path). " +
        "targetSymbol: optional docCommentId of one method/constructor (from Search(mode: symbol)); only calls to it are converted. " +
        "minParameters: only convert calls whose method has at least this many parameters (default 2, or 1 when targetSymbol is given). " +
        "literalArgumentsOnly: only name arguments that are literals (numbers, strings, true/false/null/default). " +
        "Skipped by design: params methods, expression trees (CS0853), delegate invokes, generated code, already-named arguments. " +
        "mode: preview reports per-file counts without writing; apply writes through the compile gate. Mode is mandatory - use preview first. " +
        "Returns per-file call-site and argument counts, plus changeId on apply, or a structured error naming the parameter and a correct value.")]
    public Task<object> NamedArgumentsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("solution: all projects. project: the project named by scopeName. file: the file named by scopeName.")] NamedArgumentsScope scope,
        [Description("Project name (scope: project) or file path (scope: file). Required for scope project or file; must be omitted for scope: solution.")] string? scopeName,
        [Description("Optional docCommentId of one method or constructor; only calls to it are converted. From Search(mode: symbol), pass exactly as returned, do not construct.")] string? targetSymbol,
        [Description("Minimum parameter count of the called method. Omit for the default (2, or 1 when targetSymbol is given).")] int? minParameters,
        [Description("true: only name literal arguments. false: name every positional argument.")] bool literalArgumentsOnly,
        [Description("preview: report counts without writing. apply: perform the changes.")] SemanticReplaceMode mode,
        CancellationToken cancellationToken = default) => _namedArgumentsService.NamedArgumentsTool(reason, scope, scopeName, targetSymbol, minParameters, literalArgumentsOnly, mode, cancellationToken);
}
