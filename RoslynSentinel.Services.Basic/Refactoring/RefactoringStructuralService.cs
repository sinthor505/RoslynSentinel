using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Refactoring;

// Decision 7 step 3 (plan_split_workspace_refactoring_tools_for_di.md): implementation half of the
// RefactoringStructuralTools/Service pair. Method bodies below are moved verbatim from
// RefactoringStructuralTools.cs (MemberTool, ModifyEnumTool, ModifyAttributeTool, ModifyModifierTool, ModifyBaseTypeTool,
// SyncTypeAndFilenameTool) plus their 3 private batch helpers (ModifyModifierBatch, ModifyAttributeBatch,
// ModifyBaseTypeBatch), each called from exactly one of the public methods above. ValidateAndApplyAsync
// is duplicated per-Service-class per Decision 1-Amendment.
public class RefactoringStructuralService
{
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly MemberEditEngine _memberEditEngine;
    private readonly DeclarationModifierEngine _declarationModifierEngine;
    private readonly StaticConversionEngine _staticConversionEngine;
    private readonly StructuralRefinementEngine _structuralRefinementEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    // Reuses ReplaceSnippetTool's batch cap (WorkspaceTools.MaxSnippetEditsPerBatch) as a starting
    // value -> these are keyword/name batchEdits rather than text blocks, so the limit is purely count-based,
    // not size-derived.
    private const int MaxModifierFamilyEditsPerBatch = 20;

    public RefactoringStructuralService(
        BasicRefactoringEngine refactoringEngine,
        MemberEditEngine memberEditEngine,
        DeclarationModifierEngine declarationModifierEngine,
        StaticConversionEngine staticConversionEngine,
        StructuralRefinementEngine structuralRefinementEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager,
        ValidationEngine validationEngine,
        ILogger logger,
        ValidateAndApplyService validateAndApply,
        ActiveToolSurface? activeToolSurface = null)
    {
        _activeToolSurface = activeToolSurface;
        _refactoringEngine = refactoringEngine;
        _memberEditEngine = memberEditEngine;
        _declarationModifierEngine = declarationModifierEngine;
        _staticConversionEngine = staticConversionEngine;
        _structuralRefinementEngine = structuralRefinementEngine;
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
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        Action? recordEffects = null) =>
        _validateAndApply.ValidateAndApplyAsync(
            _validationEngine, _workspaceManager, _logger, changes, operationName,
            dryRun, returnDiff, progress, removePaths, cancellationToken, deletePaths,
            describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, changes.Keys.Select(k => (string)k).ToList(), isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable),
            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface, removePaths, deletePaths),
            recordEffects: recordEffects);

    // Edit effect emitters (see EditEffect). Each returns the hook ValidateAndApplyHelper runs just before the write chokepoint, so the
    // effect is recorded only for a real apply and committed only if the write stands. Facts are gathered before the write.
    private Action RecordAddedEffect(IReadOnlyList<(string Display, string SimpleName, string? Container)> added, FilePathWrapper filePath) =>
        EditEffectEmitters.Added(_workspaceManager, added, filePath);

    private Task<Action> RecordRemovedEffectAsync(FilePathWrapper filePath, string memberName, string? containerName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, PreferredTarget? preferredTarget = null) =>
        EditEffectEmitters.RemovedAsync(_workspaceManager, filePath, memberName, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken, preferredTarget);

    private static string DescribeMemberOutcome(DocumentEditResult updated, string fallbackLabel)
    {
        // The engine's Message is set to e.g. "// Added FieldDeclaration '_foo'." on success - strip
        // the leading comment marker and trailing period so it composes into the tool-layer sentence.
        var message = updated.Message?.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return fallbackLabel;
        }

        var trimmed = message.TrimStart('/', ' ').TrimEnd('.');
        return trimmed.Length > 0 ? trimmed : fallbackLabel;
    }

    // A dry run writes nothing, so an "Added"/"Inserted" description is reworded as what would happen.
    private static string WordForRun(string description, bool dryRun) =>
        !dryRun ? description
        : description.StartsWith("Added ", StringComparison.Ordinal) ? "Would add " + description["Added ".Length..]
        : description.StartsWith("Inserted ", StringComparison.Ordinal) ? "Would insert " + description["Inserted ".Length..]
        : description;

    /// <summary>
    /// ModifyModifierTool add static on methods/properties: makes them static AND rewrites their instance-qualified callers as one
    /// change set (see StaticConversionEngine.ConvertMembersToStaticAsync). Returns null when the conversion took over none of the
    /// requests (a field, an already-static member, an unresolved target), so the caller falls back to the plain modifier path,
    /// which reports those cases. A refusal (instance state still used, unsupported member, unrewritable call site) is a
    /// TargetIneligible error naming the offending uses.
    /// </summary>
    private async Task<AppliedChangeSummary?> TryApplyStaticConversionAsync(IReadOnlyList<StaticConversionRequest> requests, bool autoStage, bool dryRun, bool returnDiff, string description, CancellationToken cancellationToken)
    {
        var conversion = await _staticConversionEngine.ConvertMembersToStaticAsync(requests, cancellationToken);
        if (conversion.HandledIndexes.Count == 0)
        {
            return null;
        }

        var findings = conversion.Notes.Select(n => new OtherDataItem("ModifyModifier", n, FindingSeverity.Caution)).ToList();
        if (!autoStage)
        {
            return AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, conversion.Changes, cancellationToken), findings, conversion.Changes.Keys.ToList(), description, dryRun: false, diff: null, changedContent: conversion.Changes.Count == 0 ? null : conversion.Changes, validated: false);
        }

        var apply = await ValidateAndApplyAsync(conversion.Changes, description, "ModifyModifier", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
        {
            throw new ResultErrorException(apply.Error);
        }

        var summary = AppliedChangeSummary.From(apply, conversion.Changes.Keys.ToList(), description, changedContent: conversion.Changes, validated: true);
        return summary with { OtherData = OtherDataItem.Merge(summary.OtherData, findings) };
    }

    /// <summary>
    /// The error code for a Modify*Batch rejection: the engine's code when EVERY collected error came from an engine result
    /// that carried one and they all agree (so a model can branch on NotFound vs Ambiguous), else InvalidArgument.
    /// </summary>
    private static string BatchErrorCode(IReadOnlyCollection<string> engineCodes, int totalErrorCount)
        => engineCodes.Count == totalErrorCount && engineCodes.Distinct().Count() == 1 ? engineCodes.FirstInOrder() : ToolErrorCode.InvalidArgument;

    /// <summary>
    /// Records one engine rejection: each failed edit of a <see cref="ToolBatchEditException"/> becomes its own message and
    /// its own code (so BatchErrorCode's count check still holds); any other exception becomes one message and one code; their facts are gathered into engineFacts, distinct.
    /// </summary>
    private static void AddEngineFailures(List<string> perEditErrors, List<string> engineErrorCodes, ToolException ex, List<IEngineHint> engineFacts)
    {
        if (ex is ToolBatchEditException batch && batch.Failures.Count > 0)
        {
            foreach (var failure in batch.Failures)
            {
                perEditErrors.Add(failure.Message);
                engineErrorCodes.Add(failure.ErrorCode);
                foreach (var fact in failure.Facts)
                {
                    if (!engineFacts.Contains(fact))
                    {
                        engineFacts.Add(fact);
                    }
                }
            }
            return;
        }

        perEditErrors.Add(ex.Message);
        engineErrorCodes.Add(ex.ErrorCode);
        foreach (var fact in ex.Facts)
        {
            if (!engineFacts.Contains(fact))
            {
                engineFacts.Add(fact);
            }
        }
    }

    /// <summary>
    /// <paramref name="payload"/> with the FileResolved finding of <paramref name="target"/> appended when the file name was resolved
    /// from a bare name; unchanged for a payload without an other-data list or a path used as given.
    /// </summary>
    // TODO: the view results (Member, UsingDirective, SummaryComment, MethodSignature, ConstructorParameter) have no other-data list, so a bare-name view carries no FileResolved finding; adding one is a wire-shape change.
    private static T WithFileFinding<T>(T payload, WriteTargetPath target) where T : class
        => target.Finding is null || payload is not IOtherDataResult other ? payload : (T)other.WithOtherData([target.Finding]);

    /// <summary>Resolves every batch item's wire path the way a single-file write does; the result is index-aligned with <paramref name="filePaths"/>.</summary>
    private async Task<WriteTargetPath[]> ResolveBatchTargetsAsync(IEnumerable<string?> filePaths, CancellationToken cancellationToken)
    {
        var targets = new List<WriteTargetPath>();
        foreach (var path in filePaths)
            targets.Add(await WriteTargetResolver.ResolveAsync(_workspaceManager, path, cancellationToken));
        return [.. targets];
    }

    /// <summary><paramref name="summary"/> with each distinct FileResolved finding of the batch's items appended.</summary>
    private static AppliedChangeSummary WithFileFindings(AppliedChangeSummary summary, IEnumerable<WriteTargetPath> targets) =>
        summary with { OtherData = OtherDataItem.Merge(summary.OtherData, targets.Where(t => t.Finding is not null).Select(t => t.Finding!).DistinctBy(f => f.Message).ToList()) };

    private async Task<AppliedChangeSummary> ModifyModifierBatch(List<ModifierEdit> edits, bool dryRun, bool returnDiff, CancellationToken cancellationToken)
    {
        if (edits.Count > MaxModifierFamilyEditsPerBatch)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                $"ModifyModifier: batchEdits has {edits.Count} entries (limit {MaxModifierFamilyEditsPerBatch}). Split into multiple calls."));
        }

        var perEditErrors = new List<string>();
        for (int i = 0; i < edits.Count; i++)
        {
            if (string.IsNullOrEmpty(edits[i].FilePath))
            {
                perEditErrors.Add($"batchEdits[{i}]: filePath is required.");
            }
            if (string.IsNullOrEmpty(edits[i].TargetName))
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): targetName is required.");
            }
            if (!edits[i].HasModifier)
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): modifier is required.");
            }
            if (!edits[i].HasAction)
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): action is required.");
            }
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyModifier batch rejected before resolving targets:\n" + string.Join("\n", perEditErrors)));
        }

        var finalContents = new DocumentChangeSet();
        var touchedFiles = new List<FilePathWrapper>();
        var engineErrorCodes = new List<string>();
        var engineFacts = new List<IEngineHint>();
        var handledByStaticConversion = new HashSet<int>();
        var staticNotes = new List<string>();

        // add static on a method/property converts the member AND rewrites its callers, so every such edit is resolved together
        // (a member that only calls another member converted in this same batch is fine). Anything the conversion does not
        // apply to (fields, already-static members, unresolved targets) stays with the plain modifier path below.
        var targets = await ResolveBatchTargetsAsync(edits.Select(e => e.FilePath), cancellationToken);
        var staticRequests = new List<StaticConversionRequest>();
        for (int i = 0; i < edits.Count; i++)
        {
            if (edits[i].Action == AddRemoveAction.add && edits[i].Modifier == NonAccessibilityModifier.@static)
            {
                var resolvedPath = targets[i].Path;
                if (resolvedPath.Validated)
                {
                    staticRequests.Add(new StaticConversionRequest(i, resolvedPath, edits[i].TargetName, edits[i].ContextSnippet, edits[i].LineBefore, edits[i].LineAfter));
                }
            }
        }

        if (staticRequests.Count > 0)
        {
            var conversion = await _staticConversionEngine.ConvertMembersToStaticAsync(staticRequests, cancellationToken);
            handledByStaticConversion = conversion.HandledIndexes;
            staticNotes = conversion.Notes;
            foreach (var change in conversion.Changes)
            {
                finalContents[change.Key] = change.Value;
                touchedFiles.Add(change.Key);
            }
        }

        var editsByFile = edits
            .Select((edit, index) => (edit, index))
            .Where(pair => !handledByStaticConversion.Contains(pair.index))
            .GroupBy(pair => targets[pair.index].Path);

        foreach (var fileGroup in editsByFile)
        {
            var filePathResolved = fileGroup.Key;
            if (!filePathResolved.Validated)
            {
                perEditErrors.Add($"'{fileGroup.Key}': {(filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded ? "no solution is loaded." : "path could not be resolved.")}");
                continue;
            }

            if (finalContents.ContainsKey(filePathResolved))
            {
                // Both halves were computed against the file's original text, so they cannot be merged: refuse rather than drop one.
                perEditErrors.Add($"'{filePathResolved}': this file is changed both by an 'add static' conversion (which also rewrites callers) and by other modifier batchEdits ({string.Join(", ", fileGroup.Select(p => $"batchEdits[{p.index}]"))}). Split them into separate calls.");
                continue;
            }

            var engineEdits = fileGroup.Select(pair => new ModifierBatchItem(
                pair.index,
                pair.edit.TargetName,
                pair.edit.Modifier.ToString(),
                pair.edit.Action,
                pair.edit.ContextSnippet,
                pair.edit.LineBefore,
                pair.edit.LineAfter)).ToList();

            DocumentEditResult updated;
            try
            {
                updated = await _declarationModifierEngine.ApplyModifierBatchAsync(filePathResolved, engineEdits, cancellationToken);
            }
            catch (ToolException ex)
            {
                AddEngineFailures(perEditErrors, engineErrorCodes, ex, engineFacts);
                continue;
            }
            finalContents[filePathResolved] = updated.UpdatedText;
            touchedFiles.Add(filePathResolved);
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(BatchErrorCode(engineErrorCodes, perEditErrors.Count), BatchFailureMessage.Compose("ModifyModifier batch rejected - nothing was changed; every file is exactly as you last read it:", perEditErrors)) { Facts = engineFacts });
        }

        var apply = await ValidateAndApplyAsync(finalContents, $"Batch-modified {edits.Count} modifier edit(s) across {touchedFiles.Count} file(s).", "ModifyModifier", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        var description = $"Applied {edits.Count} modifier edit(s) across {touchedFiles.Count} file(s)." + (handledByStaticConversion.Count > 0 ? $" {handledByStaticConversion.Count} add-static edit(s) also rewrote instance-qualified callers." : string.Empty);
        var summary = WithFileFindings(AppliedChangeSummary.From(apply, touchedFiles, description), targets);
        return summary with { OtherData = OtherDataItem.Merge(summary.OtherData, staticNotes.Select(n => new OtherDataItem("ModifyModifier", n, FindingSeverity.Caution)).ToList()) };
    }

    /// <summary>
    /// 'attribute' is an accepted alias for 'existingAttribute' (small models reach for the shorter name on action: add,
    /// where nothing "exists" yet). Returns the effective attribute source, or null with <paramref name="error"/> set when
    /// both were supplied with different values - silently preferring one would apply an attribute the caller did not
    /// necessarily mean.
    /// </summary>
    private static string? ResolveAttributeAlias(string? existingAttribute, string? attribute, string where, out string? error)
    {
        error = null;
        static string Normalize(string value) => value.Trim().TrimStart('[').TrimEnd(']').Trim();
        if (!string.IsNullOrWhiteSpace(existingAttribute) && !string.IsNullOrWhiteSpace(attribute)
            && !string.Equals(Normalize(existingAttribute), Normalize(attribute), StringComparison.Ordinal))
        {
            error = $"{where}: 'attribute' and 'existingAttribute' are aliases for the same value but were both supplied with different values ('{attribute}' vs '{existingAttribute}'). Supply only one of them.";
            return null;
        }

        return string.IsNullOrWhiteSpace(existingAttribute) ? attribute : existingAttribute;
    }

    /// <summary>
    /// The one wording definition of the attribute-removal report: one line per (target, attribute name) group. A group of
    /// one reads as a single attribute (name, source text); a group of several as multiple same-named attributes (name,
    /// count, each removed attribute's source text). Call it per file: equal target names in two files are two groups.
    /// </summary>
    private static List<string> FormatRemovedAttributeReport(IEnumerable<RemovedAttribute> removed)
    {
        var lines = new List<string>();
        foreach (var group in removed.GroupBy(r => (r.TargetName, r.AttributeName)))
        {
            var sources = group.Select(r => $"`{r.Source}`").ToList();
            lines.Add(sources.Count == 1
                ? $"Removed single attribute '{group.Key.AttributeName}' from '{group.Key.TargetName}': {sources[0]}."
                : $"Removed multiple same-named attributes '{group.Key.AttributeName}' from '{group.Key.TargetName}': {sources.Count} attributes: {string.Join(", ", sources)}.");
        }

        return lines;
    }

    /// <summary>One Info <see cref="OtherDataItem"/> per report line; null when there are none.</summary>
    private static List<OtherDataItem>? AttributeReportItems(IReadOnlyList<string>? lines)
        => lines is { Count: > 0 }
            ? lines.Select(line => new OtherDataItem(OtherDataItem.Sources.ModifyAttribute, line, FindingSeverity.Info)).ToList()
            : null;

    private async Task<AppliedChangeSummary> ModifyAttributeBatch(List<AttributeEdit> edits, bool dryRun, bool returnDiff, CancellationToken cancellationToken)
    {
        if (edits.Count > MaxModifierFamilyEditsPerBatch)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                $"ModifyAttribute: batchEdits has {edits.Count} entries (limit {MaxModifierFamilyEditsPerBatch}). Split into multiple calls."));
        }

        var perEditErrors = new List<string>();
        for (int i = 0; i < edits.Count; i++)
        {
            if (string.IsNullOrEmpty(edits[i].FilePath))
            {
                perEditErrors.Add($"batchEdits[{i}]: filePath is required.");
            }
            if (string.IsNullOrEmpty(edits[i].TargetName))
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): targetName is required.");
            }
            var resolvedAttributeSource = ResolveAttributeAlias(edits[i].ExistingAttribute, edits[i].Attribute, $"batchEdits[{i}] ({edits[i].FilePath})", out var aliasError);
            if (aliasError != null)
            {
                perEditErrors.Add(aliasError);
            }
            else
            {
                edits[i].ExistingAttribute = resolvedAttributeSource ?? "";
                if (string.IsNullOrEmpty(edits[i].ExistingAttribute))
                {
                    perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): existingAttribute (or its alias 'attribute') is required.");
                }
            }
            if (edits[i].Action == AttributeModifyAction.replace && string.IsNullOrEmpty(edits[i].NewAttribute))
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): newAttribute is required for action 'replace'.");
            }
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyAttribute batch rejected before resolving targets:\n" + string.Join("\n", perEditErrors)));
        }

        var targets = await ResolveBatchTargetsAsync(edits.Select(e => e.FilePath), cancellationToken);
        var editsByFile = edits
            .Select((edit, index) => (edit, index))
            .GroupBy(pair => targets[pair.index].Path);

        var finalContents = new DocumentChangeSet();
        var touchedFiles = new List<FilePathWrapper>();
        var appliedIndexes = new HashSet<int>();
        var engineErrorCodes = new List<string>();
        var engineFacts = new List<IEngineHint>();
        var removedReportLines = new List<string>();
        foreach (var fileGroup in editsByFile)
        {
            var filePathResolved = fileGroup.Key;
            if (!filePathResolved.Validated)
            {
                perEditErrors.Add($"'{fileGroup.Key}': {(filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded ? "no solution is loaded." : "path could not be resolved.")}");
                continue;
            }

            var engineEdits = fileGroup.Select(pair => new AttributeBatchItem(
                pair.index,
                pair.edit.TargetName,
                pair.edit.ExistingAttribute,
                pair.edit.Action,
                pair.edit.NewAttribute,
                pair.edit.ContextSnippet,
                pair.edit.LineBefore,
                pair.edit.LineAfter)).ToList();

            AttributeRemovalResult removal;
            try
            {
                removal = await _declarationModifierEngine.ApplyAttributeBatchAsync(filePathResolved, engineEdits, cancellationToken);
            }
            catch (ToolException ex)
            {
                AddEngineFailures(perEditErrors, engineErrorCodes, ex, engineFacts);
                continue;
            }
            var updated = removal.Edit;
            // Never trust the number of batchEdits submitted: only the engine knows which ones changed text.
            if (updated.AppliedEditIndexes is null)
            {
                perEditErrors.Add($"'{filePathResolved}': the engine did not report which batchEdits were applied, so success cannot be confirmed.");
                continue;
            }

            foreach (var appliedIndex in updated.AppliedEditIndexes)
            {
                appliedIndexes.Add(appliedIndex);
            }

            if (updated.AppliedEditIndexes.Count == 0)
            {
                continue;
            }

            finalContents[filePathResolved] = updated.UpdatedText;
            touchedFiles.Add(filePathResolved);
            removedReportLines.AddRange(FormatRemovedAttributeReport(removal.Removed));
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(BatchErrorCode(engineErrorCodes, perEditErrors.Count), BatchFailureMessage.Compose("ModifyAttribute batch rejected - nothing was changed; every file is exactly as you last read it:", perEditErrors)) { Facts = engineFacts });
        }

        var noEffect = Enumerable.Range(0, edits.Count)
            .Where(index => !appliedIndexes.Contains(index))
            .Select(index => $"batchEdits[{index}] ({edits[index].TargetName}: {edits[index].Action} '{edits[index].ExistingAttribute}')")
            .ToList();
        if (appliedIndexes.Count == 0)
        {
            // An all-remove batch that matched nothing is a missing target, same as the single-edit remove route.
            var allRemoves = edits.Count > 0 && edits.All(edit => edit.Action == AttributeModifyAction.remove);
            throw new ResultErrorException(new ResultError(allRemoves ? ToolErrorCode.NotFound : ToolErrorCode.InvalidArgument, "ModifyAttribute batch changed nothing; every file is exactly as you last read it. No effect: " + string.Join(", ", noEffect) + ". For action 'remove' this means the attribute is not present on the target."));
        }

        var apply = await ValidateAndApplyAsync(finalContents, $"Batch-modified {appliedIndexes.Count} attribute edit(s) across {touchedFiles.Count} file(s).", "ModifyAttribute", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        var description = noEffect.Count == 0
            ? $"Applied {appliedIndexes.Count} attribute edit(s) across {touchedFiles.Count} file(s)."
            : $"Applied {appliedIndexes.Count} of {edits.Count} attribute edit(s) across {touchedFiles.Count} file(s); no effect: {string.Join(", ", noEffect)}.";
        var summary = WithFileFindings(AppliedChangeSummary.From(apply, touchedFiles, description), targets);
        summary = summary with { OtherData = OtherDataItem.Merge(summary.OtherData, AttributeReportItems(removedReportLines)) };
        if (noEffect.Count > 0)
        {
            var noEffectEdits = Enumerable.Range(0, edits.Count)
                .Where(index => !appliedIndexes.Contains(index))
                .Select(index => new BatchEditFailure(index, edits[index].TargetName, ToolErrorCode.NotFound,
                    $"{edits[index].Action} '{edits[index].ExistingAttribute}' had no effect."))
                .ToList();
            summary = summary with { NoEffectEdits = noEffectEdits };
        }
        return summary;
    }

    private async Task<AppliedChangeSummary> ModifyBaseTypeBatch(List<BaseTypeEdit> edits, bool dryRun, bool returnDiff, CancellationToken cancellationToken)
    {
        if (edits.Count > MaxModifierFamilyEditsPerBatch)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                $"ModifyBaseType: batchEdits has {edits.Count} entries (limit {MaxModifierFamilyEditsPerBatch}). Split into multiple calls."));
        }

        var perEditErrors = new List<string>();
        for (int i = 0; i < edits.Count; i++)
        {
            if (string.IsNullOrEmpty(edits[i].FilePath))
            {
                perEditErrors.Add($"batchEdits[{i}]: filePath is required.");
            }
            if (string.IsNullOrEmpty(edits[i].TypeName))
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): typeName is required.");
            }
            if (string.IsNullOrEmpty(edits[i].BaseTypeName))
            {
                perEditErrors.Add($"batchEdits[{i}] ({edits[i].FilePath}): baseTypeName is required.");
            }
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyBaseType batch rejected before resolving targets:\n" + string.Join("\n", perEditErrors)));
        }

        var targets = await ResolveBatchTargetsAsync(edits.Select(e => e.FilePath), cancellationToken);
        var editsByFile = edits
            .Select((edit, index) => (edit, index))
            .GroupBy(pair => targets[pair.index].Path);

        var finalContents = new DocumentChangeSet();
        var touchedFiles = new List<FilePathWrapper>();
        var engineErrorCodes = new List<string>();
        var engineFacts = new List<IEngineHint>();
        foreach (var fileGroup in editsByFile)
        {
            var filePathResolved = fileGroup.Key;
            if (!filePathResolved.Validated)
            {
                perEditErrors.Add($"'{fileGroup.Key}': {(filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded ? "no solution is loaded." : "path could not be resolved.")}");
                continue;
            }

            var engineEdits = fileGroup.Select(pair => new BaseTypeBatchItem(
                pair.index,
                pair.edit.TypeName,
                pair.edit.BaseTypeName,
                pair.edit.Action,
                pair.edit.ContextSnippet,
                pair.edit.LineBefore,
                pair.edit.LineAfter)).ToList();

            DocumentEditResult updated;
            try
            {
                updated = await _declarationModifierEngine.ApplyBaseTypeBatchAsync(filePathResolved, engineEdits, cancellationToken);
            }
            catch (ToolException ex)
            {
                AddEngineFailures(perEditErrors, engineErrorCodes, ex, engineFacts);
                continue;
            }
            finalContents[filePathResolved] = updated.UpdatedText;
            touchedFiles.Add(filePathResolved);
        }

        if (perEditErrors.Count > 0)
        {
            throw new ResultErrorException(new ResultError(BatchErrorCode(engineErrorCodes, perEditErrors.Count), BatchFailureMessage.Compose("ModifyBaseType batch rejected - nothing was changed; every file is exactly as you last read it:", perEditErrors)) { Facts = engineFacts });
        }

        var apply = await ValidateAndApplyAsync(finalContents, $"Batch-modified {edits.Count} base type edit(s) across {touchedFiles.Count} file(s).", "ModifyBaseType", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        var description = $"Applied {edits.Count} base type edit(s) across {touchedFiles.Count} file(s).";
        var summary = WithFileFindings(AppliedChangeSummary.From(apply, touchedFiles, description), targets);
        return summary;
    }

    public async Task<object> Member(
        ToolCallReason reason,
        string filePath,
        MemberAction operation,
        string? containerName = null,
        string? namespaceName = null,
        string? memberName = null,
        string? newMemberSource = null,
        string? insertAfterMemberName = null,
        string? insertBeforeMemberName = null,
        bool skipPrecheck = false,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        PreferredTarget? preferredTarget = null,
        string[]? memberNames = null,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        // An empty anchor is the same as none (models often send ""). All anchor validation happens here, before any write.
        insertAfterMemberName = string.IsNullOrEmpty(insertAfterMemberName) ? null : insertAfterMemberName;
        insertBeforeMemberName = string.IsNullOrEmpty(insertBeforeMemberName) ? null : insertBeforeMemberName;
        if (insertAfterMemberName != null && insertBeforeMemberName != null)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: insertAfterMemberName and insertBeforeMemberName cannot both be set; pass one anchor member name, or neither to append. {RequiredParamsHint(MemberAction.addMember)}"));
        if ((insertAfterMemberName != null || insertBeforeMemberName != null) && operation != MemberAction.addMember)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: insertAfterMemberName/insertBeforeMemberName apply only to operation 'addMember', not '{operation}'{(operation == MemberAction.addTopLevelType ? " (the type is always appended)" : string.Empty)}. Nothing was written; omit them for '{operation}'."));

        memberNames = memberNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToArray() is { Length: > 0 } named ? named : null;
        if (memberNames != null && operation != MemberAction.remove)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: memberNames applies only to operation 'remove', not '{operation}'. Nothing was written."));

        if (operation == MemberAction.view)
            return WithFileFinding(await MemberViewAsync(filePathResolved, containerName, memberName, contextSnippet, lineBefore, lineAfter, preferredTarget, cancellationToken), writeTarget);

        if (operation == MemberAction.replace)
            return WithFileFinding(await MemberReplaceAsync(filePathResolved, containerName, memberName, newMemberSource, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, requestParams, cancellationToken), writeTarget);

        if (operation == MemberAction.remove && memberNames != null)
        {
            if (!string.IsNullOrEmpty(memberName))
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "Member: pass memberName (one member) or memberNames (several) to operation 'remove', not both. Nothing was written."));
            if (preferredTarget != null || !string.IsNullOrEmpty(contextSnippet) || !string.IsNullOrEmpty(lineBefore) || !string.IsNullOrEmpty(lineAfter))
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "Member: contextSnippet, lineBefore, lineAfter and preferredTarget select one declaration and are not accepted with memberNames; containerName applies to every name. Nothing was written."));
            return WithFileFinding(await MemberRemoveSetAsync(filePathResolved, containerName, memberNames, skipPrecheck, dryRun, returnDiff, cancellationToken), writeTarget);
        }

        if (operation == MemberAction.remove)
            return WithFileFinding(await MemberRemoveAsync(filePathResolved, containerName, memberName, skipPrecheck, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, preferredTarget, cancellationToken), writeTarget);

        // operation is addMember or addTopLevelType below (a generated typed property/field is the TypedMember tool).
        if (operation == MemberAction.addTopLevelType)
            return WithFileFinding(await MemberAddTopLevelTypeAsync(filePathResolved, operation, containerName, namespaceName, newMemberSource, autoStage, dryRun, returnDiff, cancellationToken), writeTarget);

        if (operation == MemberAction.addMember)
        {
            if (string.IsNullOrEmpty(containerName))
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: containerName is required for operation 'addMember'. {RequiredParamsHint(operation)}"));
            if (string.IsNullOrEmpty(newMemberSource))
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: newMemberSource is required for operation 'addMember'. {RequiredParamsHint(operation)}"));
        }

        if (await _symbolNavigationEngine.IsEnumContainerAsync(filePathResolved, containerName!, contextSnippet, lineBefore, lineAfter, cancellationToken))
            return WithFileFinding(await MemberAddEnumMemberAsync(filePathResolved, containerName, newMemberSource, insertAfterMemberName, insertBeforeMemberName, contextSnippet, lineBefore, lineAfter, autoStage, dryRun, returnDiff, cancellationToken), writeTarget);

        return WithFileFinding(await MemberAddToContainerAsync(filePathResolved, containerName, newMemberSource, insertAfterMemberName, insertBeforeMemberName, contextSnippet, lineBefore, lineAfter, autoStage, dryRun, returnDiff, cancellationToken), writeTarget);
    }

    private async Task<object> MemberViewAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string? memberName,
    string? contextSnippet,
    string? lineBefore,
    string? lineAfter,
    PreferredTarget? preferredTarget,
    CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(memberName))
        {
            // TODO: GetMemberSourceAsync still returns a 4-tuple; return MemberSourceInfo directly (S3 item h, callers: this, WorkspaceFileEditService, 11 test sites in MemberRefactoringTests)
            var (_, message, _, source) = await _symbolNavigationEngine.GetMemberSourceAsync(filePathResolved, memberName, containerName, contextSnippet, lineBefore, lineAfter, MemberReadDefaultOptions.Apply(preferredTarget), cancellationToken: cancellationToken);
            return FileEdits.MemberSourcePaging.ToViewResult(source!, message, (string)filePathResolved);
        }

        if (string.IsNullOrEmpty(containerName))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "Member: containerName is required for operation 'view' when memberName is not given."));

        var members = await _symbolNavigationEngine.GetContainerMembersAsync(filePathResolved, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return new MemberViewResult(members);
    }

    private async Task<object> MemberReplaceAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string? memberName,
    string? newMemberSource,
    string? contextSnippet,
    string? lineBefore,
    string? lineAfter,
    bool dryRun,
    bool returnDiff,
    RequestContext<CallToolRequestParams>? requestParams,
    CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(memberName) || string.IsNullOrEmpty(newMemberSource))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "Member: memberName and newMemberSource are required for operation 'replace'."));

        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        await _memberEditEngine.RequireContainerMatchAsync(filePathResolved, memberName, containerName, "replace", cancellationToken);
        var replaceEnumName = await _symbolNavigationEngine.TryGetEnumMemberContainerNameAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);
        if (replaceEnumName != null)
        {
            var enumReplaceHint = $"Retry using {ToolCallHint.Call("ModifyEnum", ("enumName", replaceEnumName))} directly with the full desired member list if this keeps failing.";
            DocumentEditResult enumReplaced;
            try
            {
                enumReplaced = await _declarationModifierEngine.ReplaceEnumMemberAsync(filePathResolved, replaceEnumName, memberName, newMemberSource, contextSnippet, lineBefore, lineAfter, cancellationToken);
            }
            catch (ToolException toolEx)
            {
                var mappedError = ToolErrorMapper.ToResultError(toolEx, _workspaceManager, "Member");
                throw new ResultErrorException(mappedError with { Message = $"{mappedError.Message} {enumReplaceHint}" });
            }
            if (RefactoringToolHelpers.CheckUpdatedText(enumReplaced, "Member", filePathResolved, recoveryHint: enumReplaceHint) is { } enumReplaceNoWrite)
                return enumReplaceNoWrite;

            var enumReplaceChanges = new DocumentChangeSet { [filePathResolved] = enumReplaced.UpdatedText };
            var enumReplaceApply = await ValidateAndApplyAsync(enumReplaceChanges, $"Replaced '{memberName}' in enum '{replaceEnumName}'.", "Member", dryRun, returnDiff, progress.ToEngineProgress(), cancellationToken: cancellationToken);
            if (enumReplaceApply.Error is not null)
                throw new ResultErrorException(enumReplaceApply.Error);
            return AppliedChangeSummary.From(enumReplaceApply, [filePathResolved], $"Replaced '{memberName}' in enum '{replaceEnumName}' in {Path.GetFileName(filePathResolved)}.");
        }

        var result = await _memberEditEngine.ReplaceMemberWithAdditionsAsync(filePathResolved, memberName, newMemberSource, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);
        if (result.Outcome == EditOutcome.AlreadyInTargetState && RefactoringToolHelpers.CheckUpdatedText(result, "Member", filePathResolved) is { } replaceAlreadyInStateResult)
            return replaceAlreadyInStateResult;
        var changes = new DocumentChangeSet { [filePathResolved] = result.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"Replace member '{memberName}'.", "Member", dryRun, returnDiff, progress.ToEngineProgress(), cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        var replaceAddedClause = AddedMembersClause(result.Message);
        var summary = AppliedChangeSummary.From(apply, [filePathResolved], $"Replaced '{memberName}'{replaceAddedClause} in {Path.GetFileName(filePathResolved)}.");
        var replaceNotes = (result.Warnings ?? []).ToList();
        if (result.DroppedMembers is { Count: > 0 } dropped)
            replaceNotes.Add($"{(dryRun ? "Would remove" : "Removed")} {dropped.Count} member(s) of '{memberName}' that newMemberSource does not declare: {string.Join("; ", dropped)}.");
        return summary with { OtherData = OtherDataItem.Merge(summary.OtherData, replaceNotes.Select(n => new OtherDataItem(OtherDataItem.Sources.Member, n, FindingSeverity.Caution)).ToList()) };
    }

    /// <summary>Names the members a replace-with-additions added, read from the engine Message ("... ; added X after it."); empty when none were added.</summary>
    private static string AddedMembersClause(string? engineMessage)
    {
        const string marker = "; added ";
        const string suffix = " after it.";
        var start = engineMessage?.IndexOf(marker, StringComparison.Ordinal) ?? -1;
        if (start < 0)
            return string.Empty;
        var names = engineMessage![(start + marker.Length)..];
        if (names.EndsWith(suffix, StringComparison.Ordinal))
            names = names[..^suffix.Length];
        return $" and added {names}";
    }

    /// <summary>Serializes at most 10 entries (keeps the Member(remove) refusal bounded for heavily used members) and appends " (+N more)" outside the JSON when truncated.</summary>
    private static string SerializeCapped<T>(IReadOnlyList<T> items)
    {
        const int cap = 10;
        var json = System.Text.Json.JsonSerializer.Serialize(items.Take(cap));
        return items.Count > cap ? $"{json} (+{items.Count - cap} more)" : json;
    }

    private async Task<object> MemberRemoveAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string? memberName,
    bool skipPrecheck,
    string? contextSnippet,
    string? lineBefore,
    string? lineAfter,
    bool dryRun,
    bool returnDiff,
    PreferredTarget? preferredTarget,
    CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(memberName))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "Member: operation 'remove' needs memberName (one member) or memberNames (several members of this file)."));

        // Resolves the target first so a wrong container or an ambiguity is reported before the caller precheck below.
        var removalNode = await _memberEditEngine.RequireRemovalTargetAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, preferredTarget, cancellationToken);
        // The effect and the post-removal check follow what was resolved, so a constructor reached by containerName is not mistaken for its type.
        var resolvedPreference = preferredTarget ?? (removalNode is ConstructorDeclarationSyntax ? PreferredTarget.constructor : removalNode is BaseTypeDeclarationSyntax ? PreferredTarget.@class : (PreferredTarget?)null);

        // A type declaration (class/interface/struct/record/enum) is removed through SafeDeleteSymbolAsync, which has its own usage check
        // that ignores references inside the type's own span; the caller/implementation precheck below is member-oriented and would count those self-references.
        var isTypeTarget = !skipPrecheck && await _memberEditEngine.IsTypeRemovalTargetAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken, preferredTarget);
        // A local function is covered by the engine's semantic usage check (SymbolFinder over the solution). The name-based
        // caller/implementation precheck below could match a same-named member elsewhere, so it is skipped for a local function.
        var isLocalFunctionTarget = await _memberEditEngine.IsLocalFunctionRemovalTargetAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken, preferredTarget);
        // A constructor is covered by the engine's semantic usage check too. With no removal target there is nothing to
        // check, and the engine's removal below reports the miss.
        if (!skipPrecheck && !isTypeTarget && !isLocalFunctionTarget && removalNode is not (null or ConstructorDeclarationSyntax))
        {
            // The precheck searches the symbols of the declaration resolved above, never the name again.
            var callers = await _symbolNavigationEngine.FindCallersOfDeclarationAsync(filePathResolved, removalNode.Span, cancellationToken);
            var implementations = await _symbolNavigationEngine.FindImplementationsOfDeclarationAsync(filePathResolved, removalNode.Span, cancellationToken);
            if (callers.Count > 0 || implementations.Count > 0)
            {
                var parts = new List<string>();
                if (callers.Count > 0) parts.Add($"{callers.Count} caller(s)");
                if (implementations.Count > 0) parts.Add($"{implementations.Count} implementation(s)");
                var offer = implementations.Count == 0
                    ? await FindSharedMethodOfferAsync(filePathResolved, removalNode, memberName, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken)
                    : null;
                var offerText = offer is null
                    ? string.Empty
                    : $" One using static method takes these calls: {offer.Factory}. This call points the callers at it: {offer.ReplaceCall} ; this call then removes the local copy: {offer.RemoveCall}";
                throw new ResultErrorException(new ResultError(ToolErrorCode.TargetIneligible,
                    $"Member: '{memberName}' has {string.Join(" and ", parts)} - refusing to remove. " +
                    "skipPrecheck: true skips only this caller/implementation precheck; the engine still refuses a member with usages in the solution (semantic references, doc-comment crefs included). Resolve the callers/implementations first, or pass skipPrecheck: true to reach the engine check. " +
                    $"Callers: {SerializeCapped(callers)}. " +
                    $"Implementations: {SerializeCapped(implementations)}." + offerText,
                    StructuredDetail: offer is null ? null : [offer]));
            }
        }

        // Only an enum member resolved above goes through the enum probe; any other target would leave the probe with two candidates and refuse.
        var removeEnumName = removalNode is EnumMemberDeclarationSyntax
            ? await _symbolNavigationEngine.TryGetEnumMemberContainerNameAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken)
            : null;
        if (removeEnumName != null)
        {
            var enumRemoveHint = $"Retry using {ToolCallHint.Call("ModifyEnum", ("enumName", removeEnumName))} directly with the full desired member list if this keeps failing.";
            DocumentEditResult enumRemoved;
            try
            {
                enumRemoved = await _declarationModifierEngine.RemoveEnumMemberAsync(filePathResolved, removeEnumName, memberName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            }
            catch (ToolException toolEx)
            {
                var mappedError = ToolErrorMapper.ToResultError(toolEx, _workspaceManager, "Member");
                throw new ResultErrorException(mappedError with { Message = $"{mappedError.Message} {enumRemoveHint}" });
            }
            if (RefactoringToolHelpers.CheckUpdatedText(enumRemoved, "Member", filePathResolved, recoveryHint: enumRemoveHint) is { } enumRemoveNoWrite)
                return enumRemoveNoWrite;

            var enumRemoveChanges = new DocumentChangeSet { [filePathResolved] = enumRemoved.UpdatedText };
            var enumRemoveEffect = dryRun ? null : await RecordRemovedEffectAsync(filePathResolved, memberName, containerName ?? removeEnumName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            var enumRemoveApply = await ValidateAndApplyAsync(enumRemoveChanges, $"Removed '{memberName}' from enum '{removeEnumName}'.", "Member", dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: enumRemoveEffect);
            if (enumRemoveApply.Error is not null)
                throw new ResultErrorException(enumRemoveApply.Error);
            return AppliedChangeSummary.From(enumRemoveApply, [filePathResolved], $"Removed '{memberName}' from enum '{removeEnumName}' in {Path.GetFileName(filePathResolved)}.", workspaceVersion: _workspaceManager.WorkspaceVersion);
        }

        var result = await _memberEditEngine.RemoveMemberAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable, cancellationToken: cancellationToken, preferredTarget: preferredTarget);

        var changes = new DocumentChangeSet { [filePathResolved] = result.UpdatedText };
        var removeEffect = dryRun ? null : await RecordRemovedEffectAsync(filePathResolved, memberName, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken, resolvedPreference);
        var apply = await ValidateAndApplyAsync(changes, $"Remove member '{memberName}'.", "Member", dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: removeEffect);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        var removeMessage = $"Removed '{memberName}' from {Path.GetFileName(filePathResolved)}.";
        var engineWarning = result.Warnings is { Count: > 0 } ? string.Join(" ", result.Warnings) : null;
        if (engineWarning != null)
            removeMessage += " " + engineWarning;
        string? removeWarning = null;
        if (!apply.DryRun)
        {
            var stillPresent = await _memberEditEngine.IsDeclarationStillPresentAsync(filePathResolved, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken, includeLocalFunctions: isLocalFunctionTarget, preferredTarget: resolvedPreference);
            if (stillPresent == false)
            {
                removeMessage += $" Verified: a repeat lookup for '{memberName}' finds no declaration. To double-check, call {ToolCallHint.Call("GetFileOutline")} on the file.";
            }
            else if (stillPresent == true)
            {
                removeWarning = $"A declaration named '{memberName}' still resolves after removal (possibly an overload or another member of the same name); check with {ToolCallHint.Call("GetFileOutline")} on the file.";
                removeMessage += " " + removeWarning;
            }
        }
        return AppliedChangeSummary.From(apply, [filePathResolved], removeMessage, workspaceVersion: _workspaceManager.WorkspaceVersion);
    }

    // Member(remove, memberNames): the engine resolves and checks the whole set, then the file is written once.
    private async Task<object> MemberRemoveSetAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string[] memberNames,
    bool skipPrecheck,
    bool dryRun,
    bool returnDiff,
    CancellationToken cancellationToken)
    {
        var names = memberNames.Distinct(StringComparer.Ordinal).ToList();
        var result = await _memberEditEngine.RemoveMemberSetAsync(
            filePathResolved, names, containerName,
            skipPrecheck ? null : span => _symbolNavigationEngine.FindImplementationsOfDeclarationAsync(filePathResolved, span, cancellationToken),
            cancellationToken);

        var effects = new List<Action>();
        if (!dryRun)
        {
            foreach (var name in names)
                effects.Add(await RecordRemovedEffectAsync(filePathResolved, name, containerName, null, null, null, cancellationToken));
        }

        var listed = string.Join(", ", names.Select(n => $"'{n}'"));
        var changes = new DocumentChangeSet { [filePathResolved] = result.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"Remove members {listed}.", "Member", dryRun, returnDiff, cancellationToken: cancellationToken,
            recordEffects: effects.Count == 0 ? null : () => effects.ForEach(effect => effect()));
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        return AppliedChangeSummary.From(apply, [filePathResolved], $"Removed {listed} from {Path.GetFileName(filePathResolved)}.", workspaceVersion: _workspaceManager.WorkspaceVersion);
    }

    // The route offered when a static method's callers can be moved to a using static method; null when there is none,
    // or SemanticFindReplace is not callable here.
    private async Task<SharedMethodRemovalOffer?> FindSharedMethodOfferAsync(FilePathWrapper filePath, Microsoft.CodeAnalysis.SyntaxNode removalNode, string memberName, string? containerName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        if (_activeToolSurface is not null && !_activeToolSurface.IsCallable("SemanticFindReplace"))
            return null;

        var removeArguments = new List<(string Name, string Value)> { ("operation", "remove"), ("filePath", filePath.ToString()), ("memberName", memberName) };
        foreach (var (name, value) in new[] { ("containerName", containerName), ("contextSnippet", contextSnippet), ("lineBefore", lineBefore), ("lineAfter", lineAfter) })
        {
            if (!string.IsNullOrEmpty(value))
                removeArguments.Add((name, value));
        }

        // READCHOKEPOINT-CAST: the same committed solution the caller precheck searched.
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var found = await SharedMethodRemovalFinder.FindAsync(solution, filePath, removalNode.Span, cancellationToken);
        if (found is not { } shared)
            return null;

        var replaceCall = ToolCallHint.Call("SemanticFindReplace", ("operation", "replaceInvocation"), ("symbol", shared.Symbol), ("factory", shared.Factory), ("mode", "apply"));
        return new SharedMethodRemovalOffer(shared.Symbol, shared.Factory, replaceCall, ToolCallHint.Call("Member", removeArguments.ToArray()));
    }

    // Used by the addMember / addTopLevelType paths of Member (a generated typed property/field is the TypedMember tool).
    private static string RequiredParamsHint(MemberAction op) => op switch
    {
        MemberAction.addMember => "Required params for addMember: containerName, newMemberSource. Optional: insertAfterMemberName or insertBeforeMemberName.",
        MemberAction.addTopLevelType => "Required params for addTopLevelType: newMemberSource (the full type declaration). Optional: namespaceName.",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    private async Task<object> MemberAddTopLevelTypeAsync(
    FilePathWrapper filePathResolved,
    MemberAction operation,
    string? containerName,
    string? namespaceName,
    string? newMemberSource,
    bool autoStage,
    bool dryRun,
    bool returnDiff,
    CancellationToken cancellationToken)
    {
        if (containerName != null)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: containerName is not used for operation 'addTopLevelType' (there is no container - the type is added at the top level). {RequiredParamsHint(operation)} If you meant to add a member to an existing container, use {ToolCallHint.Call("Member", ("operation", "addMember"))} instead."));
        if (string.IsNullOrEmpty(newMemberSource))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Member: newMemberSource is required for operation 'addTopLevelType'. {RequiredParamsHint(operation)}"));

        var topLevelResult = await _memberEditEngine.AddTopLevelTypeAsync(filePathResolved, newMemberSource, namespaceName, cancellationToken);
        if (!autoStage)
        {
            var topLevelNoStageDescription = $"Added new top-level type to {Path.GetFileName(filePathResolved)}.";
            var topLevelNoStageChanges = string.IsNullOrEmpty(topLevelResult.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = topLevelResult.UpdatedText };
            return AppliedChangeSummary.From(
                await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, topLevelNoStageChanges, cancellationToken),
                null,
                topLevelNoStageChanges.Keys.ToList(),
                topLevelNoStageDescription,
                dryRun: false,
                diff: null,
                changedContent: topLevelNoStageChanges.Count == 0 ? null : topLevelNoStageChanges,
                validated: false);
        }
        var topLevelDescription = WordForRun($"Added new top-level type to {Path.GetFileName(filePathResolved)}.", dryRun);

        var topLevelChanges = new DocumentChangeSet { [filePathResolved] = topLevelResult.UpdatedText };
        var topLevelApply = await ValidateAndApplyAsync(topLevelChanges, topLevelDescription, "Member", dryRun, returnDiff || dryRun, cancellationToken: cancellationToken,
            recordEffects: RecordAddedEffect(MemberEditEffectFacts.DescribeAdded(newMemberSource, namespaceName, isEnumMember: false), filePathResolved));
        if (topLevelApply.Error is not null)
            throw new ResultErrorException(topLevelApply.Error);
        return AppliedChangeSummary.From(topLevelApply, [filePathResolved], topLevelDescription, validated: true);
    }

    private async Task<object> MemberAddEnumMemberAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string? newMemberSource,
    string? insertAfterMemberName,
    string? insertBeforeMemberName,
    string? contextSnippet,
    string? lineBefore,
    string? lineAfter,
    bool autoStage,
    bool dryRun,
    bool returnDiff,
    CancellationToken cancellationToken)
    {
        var enumAddHint = $"Retry using {ToolCallHint.Call("ModifyEnum", ("enumName", containerName!))} directly with the full desired member list if this keeps failing.";
        DocumentEditResult enumAdded;
        try
        {
            enumAdded = await _declarationModifierEngine.AddEnumMemberAsync(filePathResolved, containerName!, newMemberSource!, insertAfterMemberName, insertBeforeMemberName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        }
        catch (ToolException toolEx)
        {
            var mappedError = ToolErrorMapper.ToResultError(toolEx, _workspaceManager, "Member");
            throw new ResultErrorException(mappedError with { Message = $"{mappedError.Message} {enumAddHint}" });
        }
        var enumAddNoWrite = RefactoringToolHelpers.CheckUpdatedText(enumAdded, "Member", filePathResolved, recoveryHint: enumAddHint);
        if (enumAddNoWrite is not null)
            return enumAddNoWrite;

        if (!autoStage)
        {
            var enumAddNoStageDescription = $"Added member to enum '{containerName}' in {Path.GetFileName(filePathResolved)}.";
            var enumAddNoStageChanges = string.IsNullOrEmpty(enumAdded.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = enumAdded.UpdatedText };
            return AppliedChangeSummary.From(
                await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, enumAddNoStageChanges, cancellationToken),
                null,
                enumAddNoStageChanges.Keys.ToList(),
                enumAddNoStageDescription,
                dryRun: false,
                diff: null,
                changedContent: enumAddNoStageChanges.Count == 0 ? null : enumAddNoStageChanges,
                validated: false);
        }

        var enumAddDescription = WordForRun($"Added member to enum '{containerName}' in {Path.GetFileName(filePathResolved)}.", dryRun);
        var enumAddChanges = new DocumentChangeSet { [filePathResolved] = enumAdded.UpdatedText };
        var enumAddApply = await ValidateAndApplyAsync(enumAddChanges, enumAddDescription, "Member", dryRun, returnDiff || dryRun, cancellationToken: cancellationToken,
            recordEffects: RecordAddedEffect(MemberEditEffectFacts.DescribeAdded(newMemberSource, EditEffectNames.SimpleName(containerName), isEnumMember: true), filePathResolved));
        if (enumAddApply.Error is not null)
            throw new ResultErrorException(enumAddApply.Error);
        return AppliedChangeSummary.From(enumAddApply, [filePathResolved], enumAddDescription, validated: true);
    }

    private async Task<object> MemberAddToContainerAsync(
    FilePathWrapper filePathResolved,
    string? containerName,
    string? newMemberSource,
    string? insertAfterMemberName,
    string? insertBeforeMemberName,
    string? contextSnippet,
    string? lineBefore,
    string? lineAfter,
    bool autoStage,
    bool dryRun,
    bool returnDiff,
    CancellationToken cancellationToken)
    {
        DocumentEditResult updated;
        string description;
        if (insertAfterMemberName is null && insertBeforeMemberName is null)
        {
            updated = await _memberEditEngine.AddMembersAsync(filePathResolved, containerName!, newMemberSource!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
            description = $"{DescribeMemberOutcome(updated, "Added new member")} to '{containerName}' in {Path.GetFileName(filePathResolved)}.";
        }
        else if (insertAfterMemberName is not null)
        {
            updated = await _memberEditEngine.InsertMemberAfterAsync(filePathResolved, containerName!, insertAfterMemberName, newMemberSource!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
            description = $"{DescribeMemberOutcome(updated, "Inserted new member")} after '{insertAfterMemberName}' in '{containerName}' in {Path.GetFileName(filePathResolved)}.";
        }
        else
        {
            // Member has already rejected the both-set case, so only the before anchor is left.
            updated = await _memberEditEngine.InsertMemberBeforeAsync(filePathResolved, containerName!, insertBeforeMemberName!, newMemberSource!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
            description = $"{DescribeMemberOutcome(updated, "Inserted new member")} before '{insertBeforeMemberName}' in '{containerName}' in {Path.GetFileName(filePathResolved)}.";
        }

        if (!autoStage)
        {
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            return AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), description, dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false);
        }
        return await ApplyAddedMemberAsync(updated, description, filePathResolved, "Member", dryRun, returnDiff, cancellationToken,
            RecordAddedEffect(MemberEditEffectFacts.DescribeAdded(newMemberSource, EditEffectNames.SimpleName(containerName), isEnumMember: false), filePathResolved));
    }

    /// <summary>
    /// Shared tail of the add paths (Member's addMember branch and TypedMember): validates and
    /// writes the already-computed <paramref name="updated"/> text and wraps the result as an AppliedChangeSummary.
    /// </summary>
    private async Task<AppliedChangeSummary> ApplyAddedMemberAsync(
        DocumentEditResult updated,
        string description,
        FilePathWrapper filePathResolved,
        string operationName,
        bool dryRun,
        bool returnDiff,
        CancellationToken cancellationToken,
        Action? recordEffects = null)
    {
        description = WordForRun(description, dryRun);
        var addChanges = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var addApply = await ValidateAndApplyAsync(addChanges, description, operationName, dryRun, returnDiff || dryRun, cancellationToken: cancellationToken, recordEffects: recordEffects);
        if (addApply.Error is not null)
            throw new ResultErrorException(addApply.Error);
        return AppliedChangeSummary.From(addApply, [filePathResolved], description);
    }

    /// <summary>
    /// Generates a typed property or field in an existing container (the TypedMember tool). Split out of
    /// <see cref="Member"/> so the always-loaded Member schema does not carry the nine typed-only params.
    /// </summary>
    public async Task<object> TypedMember(
        ToolCallReason reason,
        string filePath,
        string? containerName,
        TypedMemberKind? typedKind,
        string? typedName,
        string? typedType,
        string accessibility = "public",
        bool hasSetter = true,
        bool isInit = false,
        bool isReadonly = false,
        bool isStatic = false,
        bool isConst = false,
        string? initializer = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        // isConst is optional (default false) on purpose: most fields are not const and typedKind=property never uses it, so a required bool would burden every call; it exists because a model asking for a constant got a silent 'private static int' (run 20261110-020405-782 T20).
        const string requiredParamsHint = "Required params: containerName, typedKind, typedName, typedType. Optional: accessibility, hasSetter/isInit (typedKind=property), isReadonly/isStatic/isConst/initializer (typedKind=field).";
        if (string.IsNullOrEmpty(containerName))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"TypedMember: containerName is required. {requiredParamsHint}"));
        if (typedKind == null)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"TypedMember: typedKind is required. {requiredParamsHint}"));
        if (string.IsNullOrWhiteSpace(typedName) || string.IsNullOrWhiteSpace(typedType))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"TypedMember: typedName and typedType are required. {requiredParamsHint}"));

        if (isConst && typedKind != TypedMemberKind.field)
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "TypedMember: isConst applies to typedKind=field only. Drop isConst, or pass typedKind=field."));
        if (isConst && (isStatic || isReadonly))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "TypedMember: a const field is implicitly static and readonly. Drop isStatic/isReadonly and keep isConst: true, or drop isConst for a 'static readonly' field."));
        if (isConst && string.IsNullOrWhiteSpace(initializer))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "TypedMember: a const field needs an initializer. Pass initializer (for example \"1\"), or drop isConst."));
        if (await _symbolNavigationEngine.IsEnumContainerAsync(filePathResolved, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken))
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"TypedMember: '{containerName}' is an enum - typedKind (property/field generation) doesn't apply. Pass newMemberSource as a bare member token ('Name' or 'Name=IntValue') via {ToolCallHint.Call("Member", ("operation", "addMember"))} instead, or use {ToolCallHint.Call("ModifyEnum", ("enumName", containerName))} directly."));

        DocumentEditResult updated;
        string description;
        // The typed-generation path (AddPropertyAsync/AddFieldAsync) builds its source string inside the engine
        // and doesn't return it separately from the whole-file UpdatedText, so there is no ChangedContent to echo.
        if (typedKind == TypedMemberKind.property)
        {
            updated = await _memberEditEngine.AddPropertyAsync(filePathResolved, containerName, typedName, typedType, accessibility, hasSetter, isInit, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
            description = $"Added '{typedType} {typedName}' property to '{containerName}' in {Path.GetFileName(filePathResolved)}.";
        }
        else
        {
            updated = await _memberEditEngine.AddFieldAsync(filePathResolved, containerName, typedName, typedType, accessibility, isReadonly, isStatic, initializer, contextSnippet, lineBefore, lineAfter, isConst: isConst, cancellationToken: cancellationToken);
            description = $"Added '{typedType} {typedName}' field to '{containerName}' in {Path.GetFileName(filePathResolved)}.";
        }

        return WithFileFinding(await ApplyAddedMemberAsync(updated, description, filePathResolved, "TypedMember", dryRun, returnDiff, cancellationToken,
            RecordAddedEffect([($"{EditEffectNames.SimpleName(containerName)}.{typedName}", typedName, EditEffectNames.SimpleName(containerName))], filePathResolved)), writeTarget);
    }

    public async Task<AppliedChangeSummary> ModifyEnum(
        ToolCallReason reason,
        string filePath,
        string enumName,
        string values,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        var updated = await _declarationModifierEngine.ModifyEnumAsync(filePathResolved, enumName, values, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        if (!autoStage)
        {
            var noStageDescription = string.IsNullOrEmpty(updated.Message)
                ? $"Sets '{enumName}' members in {Path.GetFileName(filePathResolved)} to match the requested list."
                : $"'{enumName}' in {Path.GetFileName(filePathResolved)}: {updated.Message}.";
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), noStageDescription, dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
        }

        if (RefactoringToolHelpers.CheckUpdatedText(updated, "ModifyEnum", filePathResolved) is { } noWrite)
            return WithFileFinding(noWrite, writeTarget);

        var description = string.IsNullOrEmpty(updated.Message)
            ? $"Sets '{enumName}' members in {Path.GetFileName(filePathResolved)} to match the requested list."
            : $"'{enumName}' in {Path.GetFileName(filePathResolved)}: {updated.Message}.";

        var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, description, "ModifyEnum", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        // ChangedContent is dropped centrally by AppliedChangeSummary for a real apply: the new member list is just the caller-supplied `values` string
        // already passed in verbatim -> same reasoning as ChangeAccessibilityTool/ModifyModifierTool.
        return writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, changedContent: changes, workspaceVersion: _workspaceManager.WorkspaceVersion));
    }

    public async Task<AppliedChangeSummary> ModifyAttribute(
        ToolCallReason reason,
        string? filePath = null,
        string? targetName = null,
        string? existingAttribute = null,
        AttributeModifyAction? action = null,
        string? newAttribute = null,
        string? attribute = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        List<AttributeEdit>? batchEdits = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        bool hasSingularEdit = filePath is not null || !string.IsNullOrEmpty(targetName) || !string.IsNullOrEmpty(existingAttribute) || !string.IsNullOrEmpty(attribute) || action.HasValue;
        bool hasBatchEdit = batchEdits != null;

        if (hasSingularEdit && hasBatchEdit)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyAttribute: supply either filePath/targetName/existingAttribute/action or 'batchEdits', not both."));
        }

        if (hasBatchEdit)
        {
            if (batchEdits!.Count == 0)
            {
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyAttribute: 'batchEdits' was supplied but is empty."));
            }

            return await ModifyAttributeBatch(batchEdits, dryRun, returnDiff, cancellationToken);
        }

        var resolvedAttributeSource = ResolveAttributeAlias(existingAttribute, attribute, "ModifyAttribute", out var aliasError);
        if (aliasError != null)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, aliasError));
        }

        existingAttribute = resolvedAttributeSource;

        if (filePath is null || string.IsNullOrEmpty(targetName) || string.IsNullOrEmpty(existingAttribute) || !action.HasValue)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyAttribute: 'filePath', 'targetName', 'existingAttribute' (or its alias 'attribute'), and 'action' are all required, unless 'batchEdits' is supplied instead."));
        }

        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        if (action == AttributeModifyAction.replace && string.IsNullOrEmpty(newAttribute))
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyAttribute: newAttribute is required for action 'replace'."));
        }

        DocumentEditResult updated;
        IReadOnlyList<RemovedAttribute> removed = [];
        if (action == AttributeModifyAction.add)
        {
            updated = await _declarationModifierEngine.AddAttributeAsync(filePathResolved, targetName, existingAttribute, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else if (action == AttributeModifyAction.replace)
        {
            updated = await _declarationModifierEngine.ReplaceAttributeAsync(filePathResolved, targetName, existingAttribute, newAttribute!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else if (action == AttributeModifyAction.remove)
        {
            var removal = await _declarationModifierEngine.RemoveAttributeAsync(filePathResolved, targetName, existingAttribute, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
            updated = removal.Edit;
            removed = removal.Removed;
        }
        else
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled action '{action}'."));
        }
        if (!autoStage)
        {
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            var noStageSummary = writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), $"{action} attribute '{existingAttribute}' on '{targetName}'.", dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
            if (action == AttributeModifyAction.remove)
                noStageSummary = noStageSummary with { OtherData = OtherDataItem.Merge(noStageSummary.OtherData, AttributeReportItems(FormatRemovedAttributeReport(removed))) };
            return noStageSummary;
        }

        var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"{action} attribute '{existingAttribute}' on '{targetName}'.", "ModifyAttribute", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        var description = $"{(action == AttributeModifyAction.add ? "Added" : action == AttributeModifyAction.replace ? "Replaced" : "Removed")} '{existingAttribute}' attribute on '{targetName}' in {Path.GetFileName(filePathResolved)}.";
        var summary = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, changedContent: changes));
        if (action == AttributeModifyAction.remove)
            summary = summary with { OtherData = OtherDataItem.Merge(summary.OtherData, AttributeReportItems(FormatRemovedAttributeReport(removed))) };

        return summary;
    }

    public async Task<AppliedChangeSummary> ModifyModifier(
        ToolCallReason reason,
        string? filePath = null,
        string? targetName = null,
        NonAccessibilityModifier? modifier = null,
        AddRemoveAction? action = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        List<ModifierEdit>? batchEdits = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        bool hasSingularEdit = filePath is not null || !string.IsNullOrEmpty(targetName) || modifier.HasValue || action.HasValue;
        bool hasBatchEdit = batchEdits != null;

        if (hasSingularEdit && hasBatchEdit)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyModifier: supply either filePath/targetName/modifier/action or 'batchEdits', not both."));
        }

        if (hasBatchEdit)
        {
            if (batchEdits!.Count == 0)
            {
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyModifier: 'batchEdits' was supplied but is empty."));
            }

            return await ModifyModifierBatch(batchEdits, dryRun, returnDiff, cancellationToken);
        }

        if (filePath is null || string.IsNullOrEmpty(targetName) || !modifier.HasValue || !action.HasValue)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyModifier: 'filePath', 'targetName', 'modifier', and 'action' are all required, unless 'batchEdits' is supplied instead."));
        }

        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        if (action == AddRemoveAction.add && modifier == NonAccessibilityModifier.@static)
        {
            // add static on a method/property is a conversion, not a keyword insert: the callers' receivers change too.
            // A target the conversion does not apply to (field, already static, unresolved) falls through to the plain path below.
            var singular = await TryApplyStaticConversionAsync([new StaticConversionRequest(0, filePathResolved, targetName, contextSnippet, lineBefore, lineAfter)], autoStage, dryRun, returnDiff, $"Made '{targetName}' static in {Path.GetFileName(filePathResolved)} and rewrote its instance-qualified callers.", cancellationToken);
            if (singular != null)
            {
                return WithFileFinding(singular, writeTarget);
            }
        }

        var modifierText = modifier.Value.ToString();
        DocumentEditResult updated;
        if (action == AddRemoveAction.add)
        {
            updated = await _declarationModifierEngine.AddModifierAsync(filePathResolved, targetName, modifierText, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else if (action == AddRemoveAction.remove)
        {
            updated = await _declarationModifierEngine.RemoveModifierAsync(filePathResolved, targetName, modifierText, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled action '{action}'."));
        }
        if (!autoStage)
        {
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), $"{action} '{modifierText}' modifier on '{targetName}'.", dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
        }
        if (RefactoringToolHelpers.CheckUpdatedText(updated, "ModifyModifier", filePathResolved) is { } noWrite)
            return WithFileFinding(noWrite, writeTarget);

        var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"{action} '{modifierText}' modifier on '{targetName}'.", "ModifyModifier", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        // ChangedContent is dropped centrally by AppliedChangeSummary for a real apply: the only "new" text is the single modifier keyword the caller
        // already passed in -> same reasoning as ChangeAccessibilityTool.
        var description = $"{(action == AddRemoveAction.add ? "Added" : "Removed")} '{modifierText}' modifier on '{targetName}' in {Path.GetFileName(filePathResolved)}.";
        var summary = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, changedContent: changes));
        return summary;
    }

    public async Task<AppliedChangeSummary> ModifyBaseType(
        ToolCallReason reason,
        string? filePath = null,
        string? typeName = null,
        string? baseTypeName = null,
        AddRemoveAction? action = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        List<BaseTypeEdit>? batchEdits = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        bool hasSingularEdit = filePath is not null || !string.IsNullOrEmpty(typeName) || !string.IsNullOrEmpty(baseTypeName) || action.HasValue;
        bool hasBatchEdit = batchEdits != null;

        if (hasSingularEdit && hasBatchEdit)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyBaseType: supply either filePath/typeName/baseTypeName/action or 'batchEdits', not both."));
        }

        if (hasBatchEdit)
        {
            if (batchEdits!.Count == 0)
            {
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, "ModifyBaseType: 'batchEdits' was supplied but is empty."));
            }

            return await ModifyBaseTypeBatch(batchEdits, dryRun, returnDiff, cancellationToken);
        }

        if (filePath is null || string.IsNullOrEmpty(typeName) || string.IsNullOrEmpty(baseTypeName) || !action.HasValue)
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument,
                "ModifyBaseType: 'filePath', 'typeName', 'baseTypeName', and 'action' are all required, unless 'batchEdits' is supplied instead."));
        }

        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        DocumentEditResult updated;
        if (action == AddRemoveAction.add)
        {
            updated = await _declarationModifierEngine.AddBaseTypeAsync(filePathResolved, typeName!, baseTypeName!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else if (action == AddRemoveAction.remove)
        {
            updated = await _declarationModifierEngine.RemoveBaseTypeAsync(filePathResolved, typeName!, baseTypeName!, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        }
        else
        {
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled action '{action}'."));
        }
        if (!autoStage)
        {
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), $"{action} base type '{baseTypeName}' on '{typeName}'.", dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
        }
        if (RefactoringToolHelpers.CheckUpdatedText(updated, "ModifyBaseType", filePathResolved) is { } noWrite)
            return WithFileFinding(noWrite, writeTarget);

        var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"{action} base type '{baseTypeName}' on '{typeName}'.", "ModifyBaseType", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        // ChangedContent is dropped centrally by AppliedChangeSummary for a real apply: the only "new" text is the base type name the caller already
        // passed in -> same reasoning as ChangeAccessibilityTool/ModifyModifierTool.
        var description = $"{(action == AddRemoveAction.add ? "Added" : "Removed")} '{baseTypeName}' on '{typeName}' in {Path.GetFileName(filePathResolved)}.";
        var summary = writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], description, changedContent: changes));
        return summary;
    }

    public async Task<object> SyncTypeAndFilename(
        ToolCallReason reason,
        string filePath,
        string? targetTypeName = null,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;

        try
        {
            var result = await _structuralRefinementEngine.SyncTypeAndFilenameAsync(filePathResolved, targetTypeName, cancellationToken);
            if (result.Outcome == EditOutcome.AlreadyInTargetState)
                return WithFileFinding(RefactoringToolHelpers.CheckUpdatedText(result, "SyncTypeAndFilename", filePathResolved)!, writeTarget);

            var (newPath, content) = result.Changes.FirstInOrder();
            if (TypeFileRename.TargetExists(newPath))
            {
                throw new ResultErrorException(new ResultError(ToolErrorCode.TargetIneligible, $"SyncTypeAndFilename: target file '{newPath}' already exists - refusing to overwrite. Pass targetTypeName to pick a different type, or rename or delete the existing file first."));
            }

            // The old file goes through deletePaths (not removePaths); the why is on TypeFileRename.MoveInto, shared with RenameSymbol.
            var changes = new DocumentChangeSet();
            var deletePaths = TypeFileRename.MoveInto(changes, filePathResolved, newPath, content);
            var apply = await ValidateAndApplyAsync(changes, result.Message ?? $"Rename '{Path.GetFileName(filePathResolved)}' to '{Path.GetFileName(newPath)}'.", "SyncTypeAndFilename", dryRun, returnDiff, cancellationToken: cancellationToken, deletePaths: deletePaths);
            if (apply.Error is not null)
                throw new ResultErrorException(apply.Error);

            // dryRun: ValidateAndApplyAsync never wrote newPath or deleted filePath. Report the
            // preview as-is.
            if (apply.DryRun)
            {
                return writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved, newPath], $"[DryRun] Would rename '{Path.GetFileName(filePathResolved)}' to '{Path.GetFileName(newPath)}'.", validated: true));
            }

            // Remember the move so a later read of the old path is told the new one (FileNotFoundMessage).
            FileMoveMemory.Shared.Record(filePathResolved.Absolute, newPath.Absolute, "SyncTypeAndFilename");

            // No ChangedContent: this only moves a file to a new name -> the file's content is
            // byte-for-byte unchanged, so there is no new text to show beyond the summary.
            return writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved, newPath], $"Renamed '{Path.GetFileName(filePathResolved)}' to '{Path.GetFileName(newPath)}'.", validated: true));
        }
        catch (ResultErrorException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SyncTypeAndFilename unexpected exception for '{FilePathWrapper}'", filePathResolved);
            throw new ResultErrorException(ToolErrorMapper.ToResultError(ex, _workspaceManager, $"SyncTypeAndFilename for '{filePathResolved}'"));
        }
    }
}
