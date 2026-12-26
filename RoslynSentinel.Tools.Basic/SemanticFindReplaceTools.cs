using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Semantic find-replace with four operations. invertBoolean renames a bool property or field and
/// inverts its polarity at every site. replaceConstruction rewrites object-creation expressions of a
/// type into calls to a static factory method. removeNullForgiving deletes the redundant postfix ! on a
/// non-nullable property or field. replaceInvocation rewrites calls of one method into another. All resolve symbols by docCommentId and rewrite with
/// fixed rules (not free-form templates). Edits go through the compile gate before applying.
/// Supports preview mode (list sites without writing) or apply mode (write the changes).
/// </summary>
[McpServerToolType]
public class SemanticFindReplaceTools
{
    private readonly SemanticFindReplaceService _semanticFindReplaceService;
    private readonly ILogger<SemanticFindReplaceTools> _logger;

    public SemanticFindReplaceTools(
        SemanticReplaceEngine engine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger<SemanticFindReplaceTools> logger,
        ValidateAndApplyService validateAndApply)
    {
        _logger = logger;
        _semanticFindReplaceService = new SemanticFindReplaceService(engine, validationEngine, workspaceManager, logger, validateAndApply);
    }

    [McpServerTool(Name = "SemanticFindReplace")]
    [Produces(DataTag.ChangeId)]
    [Description("Semantic (compiler-aware, not text) find-replace. " +
        "invertBoolean renames a bool property or field and inverts its polarity at every site (true<->false, Read gets !, NegatedRead loses !). " +
        "replaceConstruction rewrites object-creation expressions of a type, including target-typed new(...), into calls to a static factory method with the argument text unchanged, e.g. new Engine(wm, log) -> TestEngines.Engine(wm, log). " +
        "replaceInvocation turns calls of method symbol into calls of method factory (both static or both instance), arguments unchanged; parameter lists must match, other uses are skipped with a reason, and rewrites inside the factory's type get a // TODO: recursion check. " +
        "removeNullForgiving deletes the postfix ! from every expression bound to a non-nullable property or field (symbol), across the solution or narrowed by projectFilter/fileFilter. " +
        "mode: preview lists the sites (before/after text) and writes nothing - use it first; apply performs the changes and returns a changeId for UndoChange. " +
        "replaceConstruction rewrites every site the factory accepts (overload resolution) and skips the rest (initializer or argument mismatches, sites inside the factory's own type); skipped sites carry file, line and unsupportedReason, at most 3 per reason, and skippedSitesNotListed counts the rest. A factory whose return type is not assignable to the constructed type refuses the whole operation. " +
        "invertBoolean alias retarget: a computed inverse alias (getter !X, setter X = !value, e.g. IsSuccess over IsError) cannot be renamed in place; pass newName = its sibling X and every reference is rewritten to X with inverted logic, the alias declaration stays for you to delete. " +
        "An unsupported invertBoolean reference (compound assignment, ++, ref argument, property pattern, == true) refuses the whole operation and lists each file:line.")]
    public Task<object> SemanticFindReplaceTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("invertBoolean (required: symbol, newName, mode; optional: projectFilter), replaceConstruction or replaceInvocation (required: symbol, factory, mode; optional: projectFilter, receiver for replaceInvocation) or removeNullForgiving (required: symbol, mode; optional: projectFilter, fileFilter; newName and factory are rejected).")] SemanticReplaceOperation operation,
        [Description("A docCommentId, passed exactly as returned by Search(mode: symbol), never constructed. invertBoolean: the bool property or field. replaceConstruction: the constructed type (T:Ns.Type), or one constructor (M:Ns.Type.#ctor(System.Int32)) to match only that overload. replaceInvocation: the method whose calls are replaced. removeNullForgiving: the non-nullable property (P:Ns.Type.Name) or field (F:Ns.Type.name).")] string symbol,
        [Description("preview: list the sites (before/after text) without writing. apply: perform the changes.")] SemanticReplaceMode mode,
        [Description("invertBoolean only (required there): the new name, a valid C# identifier; for an alias retarget, the existing sibling member the alias negates. Ignored by replaceConstruction. Rejected by removeNullForgiving.")] string? newName = null,
        [Description("replaceInvocation: the target method. replaceConstruction (required there): docCommentId of the static, non-generic factory method (e.g. M:Ns.Factories.Create(System.Int32)) whose return type is the constructed type or a subtype; pass exactly as returned by Search(mode: symbol). Ignored by invertBoolean. Rejected by removeNullForgiving.")] string? factory = null,
        [Description("Optional: project name(s), comma separated; selects the declaration when several projects declare the symbol. Omit to cover every project.")] string? projectFilter = null,
        [Description("removeNullForgiving only, optional: glob on the solution-relative path ('*' within a folder, '**' across folders), e.g. 'Proj/File.cs'; without '/' it matches the bare file name. Omit to cover every file.")] string? fileFilter = null,
        [Description("replaceInvocation of instance methods only, optional: what the new call is made on; {receiver} is the old receiver, e.g. '{receiver}.Inner'. Omit to keep it.")] string? receiver = null,
        CancellationToken cancellationToken = default) => _semanticFindReplaceService.SemanticFindReplaceTool(reason, operation, symbol, mode, newName, factory, projectFilter, fileFilter, receiver, cancellationToken);
}
