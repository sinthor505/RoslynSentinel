using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Basic.Refactoring;

// Decision 7 step 3 (plan_split_workspace_refactoring_tools_for_di.md): implementation half of the
// RefactoringExtractionDocsTools/Service pair. Method bodies below are moved verbatim from
// RefactoringStructuralTools.cs (GenerateMapping, UsingDirectiveTool, SummaryCommentTool, ExtractLocalVariableTool,
// ExtractMethodTool). ValidateAndApplyAsync is duplicated per-Service-class per Decision 1-Amendment.
public class RefactoringExtractionDocsService
{
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly MsToolAugmentEngine _msToolAugmentEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public RefactoringExtractionDocsService(
        BasicRefactoringEngine refactoringEngine,
        MsToolAugmentEngine msToolAugmentEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager,
        ValidationEngine validationEngine,
        ILogger logger,
        ValidateAndApplyService validateAndApply,
        ActiveToolSurface? activeToolSurface = null)
    {
        _activeToolSurface = activeToolSurface;
        _refactoringEngine = refactoringEngine;
        _msToolAugmentEngine = msToolAugmentEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
        _logger = logger;
        _validateAndApply = validateAndApply;
    }

    /// <summary>
    /// Validates proposed changes against the current in-memory solution and, unless
    /// <paramref name="dryRun"/> is set, writes them straight to disk (write-through -> no
    /// intermediate staging step). Rolls back any already-written files if a multi-file change
    /// partially fails, so a change never lands half-applied.
    /// </summary>
    private Task<ApplyOutcome> ValidateAndApplyAsync(
        Dictionary<FilePathWrapper, string> changes,
        string description,
        string operationName,
        bool dryRun = false,
        bool returnDiff = false,
        IProgress<EngineProgress>? progress = default,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null) =>
        _validateAndApply.ValidateAndApplyAsync(
            _validationEngine, _workspaceManager, _logger, changes, operationName,
            dryRun, returnDiff, progress, removePaths, cancellationToken, deletePaths,
            describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList(), isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable),
            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface, removePaths, deletePaths));

    public async Task<SentinelCallToolResult<object>> UsingDirective(
        ToolCallReason reason,
        string filePath,
        AddRemoveViewAction operation,
        string? namespaceName = null,
        bool simplifyExisting = false,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        try
        {
            if (operation == AddRemoveViewAction.view)
            {
                var usings = await _refactoringEngine.GetUsingDirectivesAsync(filePathResolved, cancellationToken);
                return new SentinelCallToolResult<object>() { IsError = false, SuccessData = new UsingDirectiveViewResult(usings) };
            }

            if (string.IsNullOrEmpty(namespaceName))
            {
                return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"UsingDirective: namespaceName is required for operation '{operation}'.") };
            }

            DocumentEditResult updated;
            string opName;
            if (operation == AddRemoveViewAction.add)
            {
                updated = await _refactoringEngine.AddUsingDirectiveAsync(filePathResolved, namespaceName, simplifyExisting, cancellationToken);
                opName = "Add";
            }
            else
            {
                updated = await _refactoringEngine.RemoveUsingDirectiveAsync(filePathResolved, namespaceName, cancellationToken);
                opName = "Remove";
            }

            if (RefactoringToolHelpers.RequireUpdatedText(updated, "UsingDirective", filePathResolved) is { } guardResult)
                return guardResult;

            if (!autoStage)
            {
                var noStageDescription = operation == AddRemoveViewAction.add
                    ? $"Adds 'using {namespaceName};' to {Path.GetFileName(filePathResolved)}."
                    : $"Removes 'using {namespaceName};' from {Path.GetFileName(filePathResolved)}.";
                var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                    ? new DocumentChangeSet()
                    : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), noStageDescription, dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false))
                };
            }

            var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            // returnDiff is forced to true here regardless of the caller's own returnDiff flag:
            // the add path below returns the real before/after diff in the summary, not just a preview when the caller asked for one.
            var needsDiff = returnDiff || operation == AddRemoveViewAction.add;
            var apply = await ValidateAndApplyAsync(changes, $"{opName} using {namespaceName}.", "UsingDirective", dryRun, needsDiff, cancellationToken: cancellationToken);
            if (apply.Error is not null)
                return new SentinelCallToolResult<object> { IsError = true, ErrorData = apply.Error };
            var description = operation == AddRemoveViewAction.add
                ? $"Adds 'using {namespaceName};' to {Path.GetFileName(filePathResolved)}."
                : $"Removes 'using {namespaceName};' from {Path.GetFileName(filePathResolved)}.";
            if (operation != AddRemoveViewAction.add)
            {
                return new SentinelCallToolResult<object>() { IsError = false, SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, workspaceVersion: _workspaceManager.WorkspaceVersion, changedContent: changes, validated: true) with { Diff = returnDiff ? apply.Diff : null }) };
            }

            // Diff is populated from the actual before/after document diff (apply.Diff, built by
            // ValidateAndApplyHelper.BuildDiffFromPreImages) unconditionally here - NOT gated on
            // the caller's own returnDiff flag, unlike the non-add branch above. needsDiff already
            // forced ValidateAndApplyAsync to compute apply.Diff for the add path regardless of
            // returnDiff (see the comment above needsDiff); surfacing it unconditionally is what
            // used to be guaranteed by the now-retired MemberChangedContentResult wrapper's own
            // ChangedContent field. A hardcoded "using {namespaceName};" could never reveal any
            // other change bundled into the same write (formatting drift, accessibility changes,
            // whitespace normalization, etc.) -> the caller had no way to know from this tool's own
            // result whether something unexpected also changed.
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, workspaceVersion: _workspaceManager.WorkspaceVersion, changedContent: changes, validated: true)) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UsingDirective failed for '{Namespace}' in '{FilePathWrapper}'", namespaceName, filePathResolved);
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "UsingDirective") };
        }
    }

    public async Task<SentinelCallToolResult<object>> SummaryComment(
        ToolCallReason reason,
        string filePath,
        AddRemoveViewAction operation,
        string targetName,
        string? summaryText = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? containingTypeName = null,
        PreferredTarget? preferredTarget = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        try
        {
            if (operation == AddRemoveViewAction.view)
            {
                var (_, message, text) = await _refactoringEngine.GetSummaryCommentAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, cancellationToken, preferredTarget: preferredTarget ?? PreferredTarget.constructor);
                return new SentinelCallToolResult<object>() { IsError = false, SuccessData = new SummaryCommentViewResult(text, message) };
            }

            if (operation == AddRemoveViewAction.add && string.IsNullOrEmpty(summaryText))
            {
                return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "SummaryComment: summaryText is required for operation 'add'.") };
            }

            var updated = operation == AddRemoveViewAction.add
                ? await _refactoringEngine.AddSummaryCommentAsync(filePathResolved, targetName, summaryText!, contextSnippet, lineBefore, lineAfter, containingTypeName, cancellationToken: cancellationToken, preferredTarget: preferredTarget)
                : await _refactoringEngine.RemoveSummaryCommentAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, cancellationToken: cancellationToken, preferredTarget: preferredTarget);

            // On success the engine's Message names the declaration the summary landed on.
            var landedOn = updated.Outcome == EditOutcome.Modified && updated.Message is { Length: > 0 } resolvedTarget ? resolvedTarget : $"'{targetName}'";

            // TODO: with autoStage:false, remove reports "Removed XML summary comment" even when the declaration had none
            if (!autoStage)
            {
                var noStageDescription = operation == AddRemoveViewAction.add
                    ? $"Added XML summary comment to {landedOn} in {Path.GetFileName(filePathResolved)}."
                    : $"Removed XML summary comment from {landedOn} in {Path.GetFileName(filePathResolved)}.";
                var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                    ? new DocumentChangeSet()
                    : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), noStageDescription, dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false))
                };
            }

            if (RefactoringToolHelpers.RequireUpdatedText(updated, "SummaryComment", filePathResolved) is { } guardResult)
                return guardResult;

            var description = operation == AddRemoveViewAction.add
                ? $"{(dryRun ? "Would add" : "Added")} XML summary comment to {landedOn} in {Path.GetFileName(filePathResolved)}."
                : $"{(dryRun ? "Would remove" : "Removed")} XML summary comment from {landedOn} in {Path.GetFileName(filePathResolved)}.";

            var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            var apply = await ValidateAndApplyAsync(changes, description, "SummaryComment", dryRun, returnDiff, cancellationToken: cancellationToken);
            if (apply.Error is not null)
                return new SentinelCallToolResult<object> { IsError = true, ErrorData = apply.Error };
            var summary = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, changedContent: changes, validated: true));

            return new SentinelCallToolResult<object> { IsError = false, SuccessData = summary };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SummaryComment failed for '{TargetName}' in '{FilePathWrapper}'", targetName, filePathResolved);
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "SummaryComment") };
        }
    }

    public async Task<SentinelCallToolResult<object>> ExtractLocalVariable(
        ToolCallReason reason,
        string filePath,
        string exactExpressionText,
        string variableName,
        string? lineBefore = null,
        string? lineAfter = null,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        try
        {
            var result = await _refactoringEngine.ExtractLocalVariableAsync(filePathResolved, exactExpressionText, variableName, lineBefore, lineAfter, cancellationToken: cancellationToken);
            if (RefactoringToolHelpers.RequireUpdatedText(result, "ExtractLocalVariable", filePathResolved) is { } guardResult)
            {
                return guardResult;
            }

            var createdName = result.ExtractedVariableName ?? variableName;
            var changes = new DocumentChangeSet { [filePathResolved] = result.UpdatedText };
            var apply = await ValidateAndApplyAsync(changes, $"Extract local variable '{createdName}'.", "ExtractLocalVariable", dryRun, returnDiff, cancellationToken: cancellationToken);
            if (apply.Error is not null)
                return new SentinelCallToolResult<object> { IsError = true, ErrorData = apply.Error };
            // Not wired into MemberChangedContentResult: unlike MemberTool/ConstructorParameterTool, the new
            // declaration text isn't caller-supplied or separately exposed -> DocumentEditResult only
            // returns the whole-file UpdatedText, so reconstructing just the new "var x = ..." line
            // here would mean duplicating ExtractLocalVariableAsync's formatting logic. Revisit only
            // if that engine method is changed to return the new declaration text alongside UpdatedText.
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], $"Extracted '{createdName}' as a local variable in {Path.GetFileName(filePathResolved)}.", validated: false)) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ExtractLocalVariable failed for '{VariableName}' in '{FilePathWrapper}'", variableName, filePathResolved);
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ExtractLocalVariable") };
        }
    }

    public async Task<SentinelCallToolResult<AppliedChangeSummary>> ExtractMethod(
        ToolCallReason reason,
        string filePath,
        string newMethodName,
        string? exactSourceBlock = null,
        string? wholeBodyOf = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("ExtractMethod: {File} method={Name}", filePathResolved, newMethodName);
        }
        try
        {
            var useWholeBody = !string.IsNullOrWhiteSpace(wholeBodyOf);
            var argumentError = useWholeBody == !string.IsNullOrWhiteSpace(exactSourceBlock)
                ? $"ExtractMethod takes exactly one of exactSourceBlock or wholeBodyOf; {(useWholeBody ? "both were" : "neither was")} given. exactSourceBlock selects the pasted statements; wholeBodyOf selects the whole body of the named method."
                : useWholeBody && (!string.IsNullOrWhiteSpace(lineBefore) || !string.IsNullOrWhiteSpace(lineAfter))
                    ? "ExtractMethod: lineBefore and lineAfter locate exactSourceBlock and have no effect with wholeBodyOf."
                    : null;

            // The engine is not called on an argument error, so a null result means the arguments were refused.
            var result = argumentError is not null
                ? null
                : await _msToolAugmentEngine.ExtractMethodSafeAsync(
                    filePathResolved, newMethodName, useWholeBody ? wholeBodyOf! : exactSourceBlock!, lineBefore, lineAfter,
                    extractEntireBody: useWholeBody, bodyNameParameter: nameof(wholeBodyOf), cancellationToken: cancellationToken);

            if (result is null || result.IsError)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = true,
                    ErrorData = result is null
                        ? new ResultError(ToolErrorCode.InvalidArgument, argumentError!)
                        : new ResultError(result.ErrorCode ?? ToolErrorCode.Exception, $"ExtractMethod: {result.Error}")
                };
            }

            if (!autoStage)
            {
                var noStageChanges = string.IsNullOrEmpty(result.UpdatedContent)
                    ? new DocumentChangeSet()
                    : new DocumentChangeSet { [filePathResolved] = result.UpdatedContent };
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = false,
                    SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), $"Extract '{newMethodName}' from '{filePathResolved}'.", dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false))
                };
            }

            if (string.IsNullOrEmpty(result.UpdatedContent))
            {
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.Exception, $"ExtractMethod: no change produced for '{filePathResolved}'.")
                };
            }

            // Not wired into MemberChangedContentResult: the extracted method's body isn't caller-
            // supplied or separately exposed -> ExtractMethodSafeAsync's result only carries the
            // whole-file UpdatedContent, so showing just the new method here would mean duplicating
            // its formatting/signature-inference logic. Revisit only if that engine method starts
            // returning the extracted method's text alongside UpdatedContent.
            var changes = new DocumentChangeSet { [filePathResolved] = result.UpdatedContent };
            var apply = await ValidateAndApplyAsync(changes, $"Extract '{newMethodName}' from '{filePathResolved}'.", "ExtractMethod", dryRun, returnDiff, cancellationToken: cancellationToken);
            if (apply.Error is not null)
                return new SentinelCallToolResult<AppliedChangeSummary> { IsError = true, ErrorData = apply.Error };
            return new SentinelCallToolResult<AppliedChangeSummary>
            {
                IsError = false,
                SuccessData = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], $"Extracted '{newMethodName}' into a new method in {Path.GetFileName(filePathResolved)}.", workspaceVersion: _workspaceManager.WorkspaceVersion, changedContent: changes, validated: true))
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ExtractMethod failed for '{NewMethodName}' in '{FilePathWrapper}'", newMethodName, filePathResolved);
            return new SentinelCallToolResult<AppliedChangeSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ExtractMethod")
            };
        }
    }
}
