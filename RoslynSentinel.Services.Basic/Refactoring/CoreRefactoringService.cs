using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// The refactoring tools every flavor serves (ChangeSignature, MoveMember, MoveAllTypesToFiles), promoted out of
/// <c>AdvancedRefactoringTools</c> so they need nothing from the Advanced engines (slice 1 of the core split).
/// </summary>
public class CoreRefactoringService
{
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly MemberMoveEngine _memberMoveEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly MemberExtractionEngine _extractionEngine;
    private readonly SignatureEditEngine _signatureEditEngine;
    private readonly ForwarderRetargetEngine _forwarderRetargetEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly ILogger _logger;
    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;
    private readonly ValidateAndApplyService _validateAndApply;

    public CoreRefactoringService(BasicRefactoringEngine refactoringEngine, MemberMoveEngine memberMoveEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ValidationEngine validationEngine, ILogger logger, ValidateAndApplyService validateAndApply, ActiveToolSurface? activeToolSurface = null, MemberExtractionEngine? extractionEngine = null, SignatureEditEngine? signatureEditEngine = null, ForwarderRetargetEngine? forwarderRetargetEngine = null)
    {
        _activeToolSurface = activeToolSurface;
        _validateAndApply = validateAndApply;
        // Optional and trailing like extractionEngine, so existing construction sites stay unchanged.
        _signatureEditEngine = signatureEditEngine ?? new SignatureEditEngine(workspaceManager);
        // Optional and trailing so existing construction sites stay unchanged; a host that does not pass the engine gets one built from the workspace manager.
        _extractionEngine = extractionEngine ?? new MemberExtractionEngine(workspaceManager);
        // Optional and trailing like the engines above, so existing construction sites stay unchanged.
        _forwarderRetargetEngine = forwarderRetargetEngine ?? new ForwarderRetargetEngine(workspaceManager);
        _refactoringEngine = refactoringEngine;
        _memberMoveEngine = memberMoveEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
        _logger = logger;
    }

    /// <summary>
    /// Validates proposed changes against the current in-memory solution and, unless
    /// <paramref name = "dryRun"/> is set, writes them straight to disk (write-through -> no
    /// intermediate staging step). Rolls back any already-written files if a multi-file change
    /// partially fails, so a change never lands half-applied.
    /// </summary>
    private Task<ApplyOutcome> ValidateAndApplyAsync(Dictionary<FilePathWrapper, string> changes, string description, string operationName, bool dryRun = false, bool returnDiff = false, IProgress<EngineProgress>? progress = default, IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default, IReadOnlyCollection<FilePathWrapper>? deletePaths = null, IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null, Action? recordEffects = null, bool createsFiles = false) => _validateAndApply.ValidateAndApplyAsync(_validationEngine, _workspaceManager, _logger, changes, operationName, dryRun, returnDiff, progress, removePaths, cancellationToken: cancellationToken, deletePaths, describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList(), isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable), expectedEdits: expectedEdits, describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface, removePaths, deletePaths), recordEffects: recordEffects, createsFiles: createsFiles);

    // Edit effect emitter for MoveMember (see EditEffect). Returns the hook ValidateAndApplyHelper runs just before the write chokepoint, so the
    // effects are recorded only for a real apply and committed only if the write stands. Facts are gathered before the write, while the committed
    // solution still holds the moved declarations: per moved member its container-qualified display name (the old container) and doc id, and for
    // all of them the target type and the file that declares it after the move.
    private async Task<Action> RecordMovedEffectAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath, IReadOnlyDictionary<FilePathWrapper, string> changes, CancellationToken cancellationToken)
    {
        // READCHOKEPOINT-CAST: the committed solution still holds the moved declarations (read before the apply).
        var committed = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var moved = new List<(string Display, string? DocId, string SimpleName)>(memberNames.Length);
        foreach (var memberName in memberNames)
        {
            moved.Add(await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, memberName, className, contextSnippet: null, lineBefore: null, lineAfter: null, cancellationToken));
        }

        var targetFile = MoveEditEffectFacts.FindTargetFile(changes, targetClassName, targetFilePath, filePath);
        var newFilePath = targetFile is null ? null : EditEffectNames.DisplayPath(targetFile, _workspaceManager.GetSolutionRoot());
        return () =>
        {
            foreach (var (display, docId, simpleName) in moved)
            {
                ToolCallContext.Current?.RecordEffect(EditEffectKind.Moved, display, docId, simpleName, newName: null, newContainer: targetClassName, newFilePath);
            }
        };
    }

    // Edit effect emitter for ChangeSignature (see EditEffect), same hook shape as RecordMovedEffectAsync. Resolves the target with the call's own
    // snippets before the write: container-qualified display name, doc id and the declaring file. Recorded as a plain "changed the signature of" fact.
    private async Task<Action> RecordSignatureChangedEffectAsync(FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, bool isConstructor, CancellationToken cancellationToken, string? containerName)
    {
        // READCHOKEPOINT-CAST: the committed solution still holds the old signature (read before the apply).
        var committed = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (display, docId, simpleName) = await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, methodName, containerName: containerName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        // A constructor shares its type's name, so DescribeExistingAsync resolves it to the type: its doc id would name the type, not the constructor.
        var symbolDocId = isConstructor ? null : docId;
        var path = EditEffectNames.DisplayPath(filePath.Absolute, _workspaceManager.GetSolutionRoot());
        return () => ToolCallContext.Current?.RecordEffect(EditEffectKind.SignatureChanged, display, symbolDocId, simpleName, newName: null, newContainer: null, path);
    }

    /// <summary>Normalized "fullPath:line" key; relative paths resolve against the solution root. Null if the path is unusable.</summary>
    private static string? FixupLineKey(string? filePath, int line, string? solutionRoot)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return null;
        }

        try
        {
            var absolute = Path.IsPathRooted(filePath) || string.IsNullOrEmpty(solutionRoot) ? filePath : Path.Combine(solutionRoot, filePath);
            return $"{Path.GetFullPath(absolute)}:{line}";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// True for refusal codes that MoveMemberTool must return as-is instead of letting the unresolved-call-site
    /// hints mask them. Public static (not internal) so tests can call it directly (kept public as when it lived in Tools.Advanced, which had no InternalsVisibleTo for its tests).
    /// </summary>
    public static bool IsRefusalThatMustNotBeMasked(string errorCode) =>
        errorCode is ToolErrorCode.CollateralChangeRefused or ToolErrorCode.EolChangeRefused;

    /// <summary>
    /// Builds the UnresolvedCallSites refusal for a move whose call sites the engine could not rewrite.
    /// messagePrefix is prepended to the standard message (empty for the default refusal).
    /// </summary>
    private static SentinelCallToolResult<AppliedChangeSummary> UnresolvedCallSitesResult(IReadOnlyList<CallSiteLedgerEntry> unresolvedEntries, string messagePrefix)
    {
        // Detail must echo e.FilePath verbatim (not Path.GetFileName): that full path is the
        // literal callSiteFixups key MoveInstanceMembersAsync matches against
        // ("{row.FilePath}:{row.Line}") - a bare filename here would silently never match.
        var detail = string.Join("; ", unresolvedEntries.Select(e => $"{e.FilePath}:{e.Line} [{e.BrokenExpression}] {e.Status} ({e.BlockReason})" + (e.CandidatesInScope.Count > 0 ? $" - candidates in scope: {string.Join(", ", e.CandidatesInScope)}" : "") + (e.SuggestedFix != null ? $" - suggested fix: {e.SuggestedFix}" : "")));
        return new SentinelCallToolResult<AppliedChangeSummary>
        {
            IsError = true,
            ErrorData = new ResultError(ToolErrorCode.UnresolvedCallSites, messagePrefix + $"{unresolvedEntries.Count} call site(s) could not be automatically rewritten, so the move was rejected. Retry with callSiteFixups keyed \"FilePath:Line\" (the full path shown below) for each site, or \"FilePath:*\" / \"*\" to apply one value to every unresolved site in a file / everywhere.", detail, unresolvedEntries.Cast<object>().ToList())
        };
    }

    /// <summary>
    /// When MoveMemberTool's compile gate rejects a change that included caller-supplied callSiteFixups,
    /// prepends a note naming the fixup value(s) whose rewritten lines carry the new errors. The raw
    /// compiler dump alone attributes them to the compiler, not to the value the caller chose, so a
    /// caller cannot otherwise tell a bad fixup expression from a genuinely unrelated break.
    /// Returns <paramref name = "error"/> unchanged when no error lands on a fixup-rewritten line.
    /// Matching uses the structured diagnostics (file + 1-based start line), never the message text.
    /// </summary>
    private static ResultError AttributeValidationErrorsToCallSiteFixups(ResultError error, DiagnosticReport? validation, IReadOnlyList<AppliedCallSiteFixup>? appliedFixups, string? solutionRoot)
    {
        if (validation == null || appliedFixups is not { Count: > 0 })
        {
            return error;
        }

        var fixupByLine = new Dictionary<string, AppliedCallSiteFixup>(StringComparer.OrdinalIgnoreCase);
        foreach (var fixup in appliedFixups)
        {
            if (FixupLineKey(fixup.FilePath, fixup.Line, solutionRoot) is { } key)
            {
                fixupByLine.TryAdd(key, fixup);
            }
        }

        var hitValues = new List<string>();
        var hitCount = 0;
        foreach (var diagnostic in validation.Diagnostics)
        {
            if (!string.Equals(diagnostic.Severity, "Error", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (FixupLineKey(diagnostic.FilePath, diagnostic.StartLine, solutionRoot) is not { } key || !fixupByLine.TryGetValue(key, out var hit))
            {
                continue;
            }

            hitCount++;
            if (!hitValues.Contains(hit.FixupValue, StringComparer.Ordinal))
            {
                hitValues.Add(hit.FixupValue);
            }
        }

        if (hitCount == 0)
        {
            return error;
        }

        const int maxValuesShown = 3;
        var valuesText = string.Join(", ", hitValues.Take(maxValuesShown).Select(v => $"'{v}'")) + (hitValues.Count > maxValuesShown ? $" (+{hitValues.Count - maxValuesShown} more)" : "");
        var note = $"{hitCount} error(s) are on lines rewritten by your callSiteFixups value(s) {valuesText} - the fixup expression itself is likely the cause. ";
        return error with
        {
            Message = note + error.Message
        };
    }

    /// <summary>
    /// The ChangeSignature summary sentence, worded from what the new parameter list does to the old one: "Adds", "Removes", "Reorders" and/or "Renames" (a new entry is an add;
    /// an existing parameter missing from the list is a remove; kept parameters out of ascending index order is a reorder). Falls back to "Changes" when none of
    /// those is detectable, e.g. the declaration could not be read.
    /// </summary>
    private static string DescribeSignatureChange(string methodName, IReadOnlyList<SignatureParameterSpec> specs, ChangeSignatureTargetShape? targetShape, string fileName, bool renamesParameters = false)
    {
        var keptIndexes = specs.OfType<ExistingParameterSpec>().Select(s => s.OriginalIndex).ToList();
        var verbs = new List<string>();
        if (specs.OfType<NewParameterSpec>().Any())
        {
            verbs.Add("adds");
        }

        if (targetShape is { } shape && keptIndexes.Count < shape.ParameterCount)
        {
            verbs.Add("removes");
        }

        if (keptIndexes.Zip(keptIndexes.Skip(1), (previous, next) => previous > next).Any(outOfOrder => outOfOrder))
        {
            verbs.Add("reorders");
        }

        if (renamesParameters)
        {
            verbs.Add("renames");
        }

        var what = verbs.Count switch
        {
            0 => "Changes",
            1 => verbs[0],
            _ => string.Join(", ", verbs.Take(verbs.Count - 1)) + " and " + verbs[^1]
        };
        what = char.ToUpperInvariant(what[0]) + what[1..];
        var target = targetShape is { IsConstructor: true } ? $"the '{methodName}' constructor" : $"'{methodName}'";
        return $"{what} parameters of {target} in {fileName}.";
    }

    /// <summary>
    /// A refusal for an entry with originalIndex that carries a type differing from the existing parameter at that index (ChangeSignature keeps that parameter's type, so the
    /// request would be silently dropped), or null. A missing/empty type, or one equal to the existing (compared ignoring whitespace), is not a difference.
    /// </summary>
    private static ResultError? RefuseTypeChange(IReadOnlyList<ChangeSignatureParameterInput> entries, IReadOnlyList<MethodParameterInfo> existing)
    {
        static string WithoutWhitespace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.OriginalIndex is not int index || index < 0 || index >= existing.Count)
            {
                continue;
            }

            var current = existing[index];
            if (string.IsNullOrWhiteSpace(entry.Type) || WithoutWhitespace(entry.Type) == WithoutWhitespace(current.ParamType))
            {
                continue;
            }

            return new ResultError(ToolErrorCode.InvalidArgument, $"ChangeSignature keeps an existing parameter's type; entry {i} (0-based) has originalIndex {index} and asks for type {entry.Type}, the existing parameter is {current.ParamType} {current.ParamName}. Options: edit the declaration and its uses in one ReplaceSnippet batchEdits call (one item per declaration or use); Member replace edits a single declaration.");
        }

        return null;
    }

    /// <summary>A refusal for a list that equals the current parameters exactly (nothing would change), or null.</summary>
    private static ResultError? RefuseIdentityList(IReadOnlyList<ChangeSignatureParameterInput> entries, int parameterCount)
    {
        var isIdentity = entries.Count == parameterCount && entries.Select((entry, position) => entry.OriginalIndex == position).All(same => same);
        return isIdentity
            ? new ResultError(ToolErrorCode.InvalidArgument, $"The requested parameter list equals the current one ({parameterCount} parameter(s), same order, none added or removed), so nothing would change. Option: pass the changed list - reorder the originalIndex entries, omit an originalIndex to remove that parameter, or add a {{name, type, defaultValue}} entry.")
            : null;
    }

    /// <summary>A refusal for a kept entry whose name is not a C# identifier (a leading @ is allowed), or null.</summary>
    private static ResultError? RefuseInvalidParameterName(IReadOnlyList<ChangeSignatureParameterInput> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].OriginalIndex is not int index || entries[i].Name is not { } name || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var trimmed = name.Trim();
            if (!SyntaxFacts.IsValidIdentifier(trimmed.StartsWith('@') ? trimmed[1..] : trimmed))
            {
                return new ResultError(ToolErrorCode.InvalidArgument, ChangeSignatureToolMessages.InvalidName(i, index, trimmed));
            }
        }

        return null;
    }

    /// <summary>
    /// The kept entries whose name differs from the existing parameter's. Empty when an originalIndex is out of range or used twice: the engine refuses that list itself.
    /// </summary>
    private static List<ParameterRename> ReadParameterRenames(IReadOnlyList<ChangeSignatureParameterInput> entries, IReadOnlyList<MethodParameterInfo> existing)
    {
        var kept = entries.Where(e => e.OriginalIndex is not null).ToList();
        var indexes = kept.Select(e => e.OriginalIndex!.Value).ToList();
        if (indexes.Any(i => i < 0 || i >= existing.Count) || indexes.Distinct().Count() != indexes.Count)
        {
            return [];
        }

        return kept
            .Where(e => !string.IsNullOrWhiteSpace(e.Name) && e.Name.Trim().TrimStart('@') != existing[e.OriginalIndex!.Value].ParamName.TrimStart('@'))
            .Select(e => new ParameterRename(e.OriginalIndex!.Value, e.Name!.Trim()))
            .ToList();
    }

    /// <summary>One entry per renamed old name that is still mentioned, with the full rows stored for GetLargeResult; null when there is none.</summary>
    private async Task<IReadOnlyList<RenamedParameterMentions>?> SummarizeRenameMentionsAsync(IReadOnlyList<RenameMentions> mentions, CancellationToken cancellationToken)
    {
        var views = new List<RenamedParameterMentions>();
        foreach (var (oldName, found) in mentions)
        {
            var detailResultId = await ResidualMentionDetailStore.StoreAsync(found, _workspaceManager.GetSolutionRoot(), cancellationToken);
            views.Add(new RenamedParameterMentions(oldName, ResidualMentionSummarizer.Note(oldName, found.Count, detailResultId is not null), ResidualMentionSummarizer.Summarize(found, oldName, detailResultId)));
        }

        return views.Count == 0 ? null : views;
    }

    private static SentinelCallToolResult<ChangeSignatureView> ChangeSignatureFailure(ResultError error) => new() { IsError = true, ErrorData = error };

    public async Task<SentinelCallToolResult<ChangeSignatureView>> ChangeSignatureTool(ToolCallReason reason, string filePath, string methodName, ChangeSignatureParameterInput[] parameters, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                               // [ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto, // RequestContext<CallToolRequestParams> requestParams = null,
    string? containerName = null, CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper resolvedFilePath = writeTarget.Path;
        try
        {
            var signatureEntry = MemberSelection.TrySplitSignature(methodName, out var bareName);
            methodName = bareName;
            var specs = new List<SignatureParameterSpec>();
            foreach (var p in parameters)
            {
                if (p.OriginalIndex is int idx)
                {
                    specs.Add(new ExistingParameterSpec(idx));
                }
                // With oldSignature auto or keepAsDeprecatedWrapper a new parameter without a defaultValue is passed through so the engine refuses it with its own explanation (the call sites and the wrapper have nothing to pass).
                else if (!string.IsNullOrEmpty(p.Name) && !string.IsNullOrEmpty(p.Type) && (!string.IsNullOrEmpty(p.DefaultValue) || oldSignature != ChangeSignatureOldSignature.remove))
                {
                    specs.Add(new NewParameterSpec(p.Name, p.Type, p.DefaultValue ?? string.Empty));
                }
                else
                {
                    return ChangeSignatureFailure(new ResultError(ToolErrorCode.InvalidArgument, "Each parameters entry must set either originalIndex (to keep an existing parameter), or all of name/type/defaultValue (to insert a new one)."));
                }
            }

            // A kept entry with a name may be a rename: renames run first, on the committed solution, and the planner then works on the renamed one.
            var target = parameters.Any(p => p.OriginalIndex is not null && !string.IsNullOrWhiteSpace(p.Name))
                ? await _signatureEditEngine.ResolveChangeSignatureTargetAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, containerName, signatureEntry, cancellationToken)
                : null;
            ParameterRenameStageResult? renameStage = null;
            List<ParameterRename> renames = [];
            var renameOnly = false;
            if (target is not null)
            {
                if ((RefuseTypeChange(parameters, target.Parameters) ?? RefuseInvalidParameterName(parameters)) is { } argumentRefusal)
                {
                    return ChangeSignatureFailure(argumentRefusal);
                }

                renames = ReadParameterRenames(parameters, target.Parameters);
            }

            if (renames.Count > 0)
            {
                renameOnly = specs.Count == target!.Parameters.Count && specs.Select((spec, position) => spec is ExistingParameterSpec kept && kept.OriginalIndex == position).All(same => same);
                if (renameOnly && oldSignature == ChangeSignatureOldSignature.keepAsDeprecatedWrapper)
                {
                    return ChangeSignatureFailure(new ResultError(ToolErrorCode.TargetIneligible, ChangeSignatureToolMessages.WrapperOnRenameOnly(methodName)));
                }

                var removedIndexes = Enumerable.Range(0, target.Parameters.Count).Except(specs.OfType<ExistingParameterSpec>().Select(s => s.OriginalIndex)).ToHashSet();
                renameStage = await ChangeSignatureRenameStage.ApplyAsync(target, renames, removedIndexes, cancellationToken);
                if (renameStage.Error is not null)
                {
                    return ChangeSignatureFailure(new ResultError(ToolErrorCode.TargetIneligible, renameStage.Error));
                }
            }

            var renamed = renameStage?.Request;
            var result = renamed is not null && renameOnly
                ? new ChangeSignatureResult(new DocumentChangeSet(), [])
                : await _signatureEditEngine.ChangeSignatureAsync(resolvedFilePath, methodName, specs, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken, oldSignature: oldSignature, containerName: containerName, signatureEntry: signatureEntry, renamedBase: renamed);
            if (result.Error is not null)
                return ChangeSignatureFailure(new ResultError(result.Code!, result.Error));
            var changes = result.Changes;
            ChangeSignatureTargetShape? targetShape;
            IReadOnlyList<RenamedParameterMentions>? residualMentions = null;
            if (renamed is not null)
            {
                targetShape = new ChangeSignatureTargetShape(target!.IsConstructor, target.Parameters);
                var newNames = renames.Select(r => r.NewName).Concat(specs.OfType<NewParameterSpec>().Select(s => s.Name)).Select(name => name.TrimStart('@')).ToHashSet(StringComparer.Ordinal);
                var composed = await ChangeSignatureRenameStage.ComposeAsync(target.Solution, renamed, result.Changes, newNames, _workspaceManager.GetSolutionRoot(), cancellationToken);
                changes = composed.Changes;
                residualMentions = await SummarizeRenameMentionsAsync(composed.Mentions, cancellationToken);
            }
            else
            {
                // TODO: a primary constructor has no shape here, so a retyped entry without a name is silently dropped for it.
                // Read before ValidateAndApplyAsync writes: after an apply the committed declaration already has the new parameter list.
                targetShape = await _signatureEditEngine.GetChangeSignatureTargetShapeAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry);
                // Nothing is written yet: the engine only computed the change set, so a refusal here leaves every file as it was (dry run and apply alike).
                if (targetShape is { } shape && (RefuseTypeChange(parameters, shape.Parameters) ?? RefuseIdentityList(parameters, shape.ParameterCount)) is { } unchangeableRefusal)
                {
                    return ChangeSignatureFailure(unchangeableRefusal);
                }
            }

            var counterparts = renameStage?.Counterparts is { Count: > 0 } rows ? rows : null;

            // Reflection-style construction (ActivatorUtilities.CreateInstance and friends) compiles after a constructor change and fails at runtime: a Caution per site, in every outcome mode.
            var reflectiveSites = result.ReflectiveConstructionSites ?? [];
            var reflectiveFindings = reflectiveSites.Take(25)
                .Select(s => new OtherDataItem("ChangeSignature", $"{s.Reason}: check {Path.GetFileName(s.FilePath)}:{s.LineNumber}", FindingSeverity.Caution))
                .ToList();
            if (reflectiveSites.Count > 25)
            {
                reflectiveFindings.Add(new OtherDataItem("ChangeSignature", $"Reflective construction listing capped at 25: {reflectiveSites.Count} site(s) in total.", FindingSeverity.Caution));
            }

            if (!autoStage)
            {
                var noStageSummaryNote = DescribeSignatureChange(methodName, specs, targetShape, Path.GetFileName(resolvedFilePath), renamed is not null);
                return new SentinelCallToolResult<ChangeSignatureView>()
                {
                    IsError = false,
                    SuccessData = new ChangeSignatureView(writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), reflectiveFindings, changes.Keys.ToList(), noStageSummaryNote, dryRun: false, diff: null, changedContent: changes, validated: false))) { Counterparts = counterparts, ResidualMentions = residualMentions }
                };
            }

            var recordSignatureChanged = !dryRun && ToolCallContext.Current is not null
                ? await RecordSignatureChangedEffectAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, targetShape is { IsConstructor: true }, cancellationToken, containerName)
                : null;
            var apply = await ValidateAndApplyAsync(changes, $"Change signature of method '{methodName}'.", "ChangeSignature", dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: recordSignatureChanged);
            if (apply.Error is not null)
                return ChangeSignatureFailure(apply.Error);
            var summaryNote = DescribeSignatureChange(methodName, specs, targetShape, Path.GetFileName(resolvedFilePath), renamed is not null);
            var wrapperFindings = new List<OtherDataItem>();
            if (result.OldSignatureOutcome == ChangeSignatureOldSignature.remove)
            {
                // The outcome is stated for remove too (and for auto resolved to remove): the caller must not have to infer it from a missing wrapper.
                summaryNote += " Old signature removed: every caller was migrated.";
            }

            if (result.WrapperSignature is not null)
            {
                if (oldSignature == ChangeSignatureOldSignature.auto)
                {
                    wrapperFindings.Add(new OtherDataItem("ChangeSignature", $"oldSignature auto kept the old signature as an [Obsolete] wrapper because {result.SkippedCallSites.Count} call site(s) could not be migrated; the compiler (CS0618) lists them.", FindingSeverity.Caution));
                }

                // Wrapper mode: say which call sites moved to the new signature and which stay on the deprecated wrapper.
                IReadOnlyList<RewrittenCallSite> migrated = result.MigratedCallSites ?? [];
                var leftOnWrapper = result.SkippedCallSites;
                summaryNote = $"Changed '{methodName}' to {result.ReplacementSignature} in {Path.GetFileName(resolvedFilePath)}; migrated {migrated.Count} call site(s); kept {result.WrapperSignature} as an [Obsolete] wrapper"
                    + (leftOnWrapper.Count > 0
                        ? $", still used by {leftOnWrapper.Count} call site(s) left on it: " + string.Join("; ", leftOnWrapper.Take(10).Select(s => $"{Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})")) + (leftOnWrapper.Count > 10 ? $"; +{leftOnWrapper.Count - 10} more" : string.Empty)
                        : ", with no call site left on it (callers outside the solution still compile)")
                    + ".";
                wrapperFindings.AddRange(leftOnWrapper.Take(25).Select(s => new OtherDataItem("ChangeSignature", $"Left on deprecated wrapper {result.WrapperSignature}: {Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})", FindingSeverity.Caution)));
                wrapperFindings.AddRange(migrated.Take(25).Select(m => new OtherDataItem("ChangeSignature", $"Migrated {m.OldText} -> {m.NewText} ({Path.GetFileName(m.FilePath)}:{m.Line})")));
                if (leftOnWrapper.Count > 25 || migrated.Count > 25)
                {
                    wrapperFindings.Add(new OtherDataItem("ChangeSignature", $"Listing capped at 25 per kind: {migrated.Count} migrated, {leftOnWrapper.Count} left on the wrapper."));
                }
            }

            wrapperFindings.AddRange(reflectiveFindings);
            var changeSignatureSummary = writeTarget.WithFinding(AppliedChangeSummary.From(apply, changes.Keys.ToList(), summaryNote, changedContent: changes, validated: true));
            return new SentinelCallToolResult<ChangeSignatureView>()
            {
                IsError = false,
                SuccessData = new ChangeSignatureView(changeSignatureSummary with { OtherData = OtherDataItem.Merge(changeSignatureSummary.OtherData, wrapperFindings) }) { Counterparts = counterparts, ResidualMentions = residualMentions }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChangeSignature failed for '{MethodName}' in '{FilePathWrapper}'", methodName, resolvedFilePath);
            return ChangeSignatureFailure(ToolErrorMapper.ToResultError(ex, _workspaceManager, "ChangeSignature"));
        }
    }

    private async Task<SentinelCallToolResult<object>> MoveAllTypesToFilesCore(DocumentChangeSet changes, bool autoStage, bool dryRun, bool returnDiff, string description, bool previewFiles, CancellationToken cancellationToken = default)
    {
        if (!autoStage)
        {
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), null, changes.Keys.ToList(), description, dryRun: false, diff: null, changedContent: changes.Count == 0 ? null : changes, validated: false)
            };
        }

        if (changes.Count == 0)
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = "No secondary types found to move."
            };
        var apply = await ValidateAndApplyAsync(changes, description, "MoveAllTypesToFiles", dryRun, returnDiff, cancellationToken: cancellationToken, createsFiles: true);
        if (apply.Error is not null)
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = apply.Error
            };
        if (previewFiles)
        {
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = new
                {
                    ChangeId = apply.ChangeId,
                    DryRun = apply.DryRun,
                    Diff = apply.Diff,
                    Description = apply.ChangeId is not null ? $"{description}. Call {ToolCallHint.Call("UndoChange", ("changeId", apply.ChangeId))} to revert if needed." : description,
                    AffectedFiles = changes.Keys.Select(kvp => Path.GetFileName(kvp)).ToList(),
                    ContentPreviews = changes.ToDictionary(kvp => Path.GetFileName(kvp.Key)!, kvp => RefactoringToolHelpers.PreviewFileContent(kvp.Value))
                }
            };
        }

        return new SentinelCallToolResult<object>()
        {
            IsError = false,
            SuccessData = AppliedChangeSummary.From(apply, changes.Keys.ToList(), description, changedContent: changes, validated: true)
        };
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: target is required for scope=file (a file path) and scope=project (a project name); ignored for scope=solution. Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> MoveAllTypesToFilesTool(ToolCallReason reason, ToolScope scope, string? target = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                             // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        try
        {
            if (scope == ToolScope.file)
            {
                if (target is null)
                {
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "target (file path) is required for scope=file.")
                    };
                }

                return await MoveAllTypesToFilesCore(await _refactoringEngine.MoveAllTypesToFilesAsync(target, cancellationToken: cancellationToken), autoStage, dryRun, returnDiff, $"Move all types to files in '{Path.GetFileName(target)}'", previewFiles: true, cancellationToken: cancellationToken);
            }

            if (scope == ToolScope.project)
            {
                if (target is null)
                {
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "target (project name) is required for scope=project.")
                    };
                }

                return await MoveAllTypesToFilesCore(await _refactoringEngine.MoveAllTypesToFilesInProjectAsync(target, cancellationToken: cancellationToken), autoStage, dryRun, returnDiff, $"Move all types to files in project '{target}'", previewFiles: false, cancellationToken: cancellationToken);
            }

            if (scope == ToolScope.solution)
            {
                return await MoveAllTypesToFilesCore(await _refactoringEngine.MoveAllTypesToFilesInSolutionAsync(cancellationToken: cancellationToken), autoStage, dryRun, returnDiff, "Move all types to files in solution", previewFiles: false, cancellationToken: cancellationToken);
            }

            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unknown scope '{scope}'. Valid: file, project, solution.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MoveAllTypesToFiles ({Scope}) failed", scope);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "MoveAllTypesToFiles")
            };
        }
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: exactly one of newNamespace and matchFolder=true must be supplied (newNamespace names one namespace for every file; matchFolder derives it from the folder path). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<AppliedChangeSummary>> ChangeNamespaceTool(ToolCallReason reason, string filePath, string? newNamespace = null, bool matchFolder = false, bool dryRun = false, CancellationToken cancellationToken = default)
    {
        static SentinelCallToolResult<AppliedChangeSummary> Failed(ResultError error) => new() { IsError = true, ErrorData = error };
        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return Failed(new ResultError(ToolErrorCode.InvalidArgument, $"ChangeNamespace: {nameof(filePath)} is empty. Options: pass a .cs file path, or a folder path to change every .cs file under it. Nothing was changed."));
            }

            var hasNamespace = !string.IsNullOrWhiteSpace(newNamespace);
            if (hasNamespace == matchFolder)
            {
                var given = hasNamespace ? $"both {nameof(newNamespace)} and {nameof(matchFolder)} were given" : $"neither {nameof(newNamespace)} nor {nameof(matchFolder)} was given";
                return Failed(new ResultError(ToolErrorCode.InvalidArgument, $"ChangeNamespace: {given}, and exactly one names the target namespace. Options: pass {nameof(newNamespace)} for one namespace for every file, or {nameof(matchFolder)} true for the namespace each file's folder path gives. Nothing was changed."));
            }

            var committed = default(Microsoft.CodeAnalysis.Solution);
            try
            {
                committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            }
            catch (SolutionNotLoadedException)
            {
                return Failed(new ResultError(ToolErrorCode.SolutionNotLoaded, "ChangeNamespace: no solution is loaded, so the files could not be resolved and nothing was changed."));
            }

            var plan = await ChangeNamespaceEngine.PlanAsync(_workspaceManager.ResolveFromWire(filePath), newNamespace, matchFolder, committed, cancellationToken);
            if (plan.Refusal is { } refusal)
            {
                return Failed(refusal);
            }

            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var facts = plan.Facts.Select(fact => new OtherDataItem("ChangeNamespace", fact, FindingSeverity.Info)).ToList();
            if (plan.Files.Count == 0)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = false,
                    SuccessData = AppliedChangeSummary.From(lineChanges: null, findings: facts, affectedFiles: [], description: "No file changed: every file already declares the target namespace, and no other file referenced its types.", dryRun: dryRun, returnDiffDeclared: false)
                };
            }

            var proposed = new DocumentChangeSet();
            foreach (var file in plan.Files)
            {
                proposed[file.FilePath] = file.NewText;
            }

            // The rewrite splices into each workspace document's text, which carries no BOM: put back the BOM of each file on disk, because the write below is verbatim.
            var affectedFiles = plan.Files.Select(file => file.FilePath).ToList();
            var changes = await MoveFileCopyAndObsolete.WithDiskBomsAsync(proposed, affectedFiles, cancellationToken);
            var apply = await _validateAndApply.ValidateAndApplyAsync(
                _validationEngine, _workspaceManager, _logger, changes, "change_namespace",
                dryRun: dryRun,
                cancellationToken: cancellationToken,
                verbatim: true,
                describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList(), isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable),
                describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface));
            if (apply.Error is { } error)
            {
                var failure = error.ErrorCode == ToolErrorCode.ValidationFailed
                    ? error with
                    {
                        Message = $"ChangeNamespace: changing the namespace of '{filePath}' would break the build; nothing was written. {error.Message}"
                    }
                    : error;
                return Failed(failure);
            }

            var description = DescribeNamespaceChange(plan, newNamespace, matchFolder, apply.DryRun, solutionRoot);
            var namespaceSummary = AppliedChangeSummary.From(apply, affectedFiles, description, returnDiffDeclared: false);
            return new SentinelCallToolResult<AppliedChangeSummary>
            {
                IsError = false,
                SuccessData = namespaceSummary with { OtherData = OtherDataItem.Merge(namespaceSummary.OtherData, facts) }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChangeNamespace failed for {FilePath}", filePath);
            return Failed(ToolErrorMapper.ToResultError(ex, _workspaceManager, "ChangeNamespace"));
        }
    }

    // Facts only: how many files and references the change touched, and the old-namespace using directives the move left unresolved with how each was handled.
    private static string DescribeNamespaceChange(CallerRewriteResult plan, string? newNamespace, bool matchFolder, bool dryRun, string? solutionRoot)
    {
        const int maxListed = 20;
        var target = matchFolder ? "the namespace the folder path gives" : $"'{newNamespace!.Trim()}'";
        var text = $"{(dryRun ? "Would change" : "Changed")} the namespace to {target}: {plan.Files.Count} file(s) rewritten, {plan.Files.Sum(file => file.ReferencesRewritten)} reference(s) updated.";
        if (plan.DanglingUsings is { Count: > 0 } dangling)
        {
            var listed = dangling.Take(maxListed).Select(item => $"{EditEffectNames.DisplayPath(item.FilePath, solutionRoot)} 'using {item.Namespace};' ({(item.Resolution == DanglingUsingResolution.Removed ? "removed" : "global using left as written")})");
            text += $" Using directives of the old namespace that bound to nothing after the move: {string.Join("; ", listed)}{(dangling.Count > maxListed ? $" and {dangling.Count - maxListed} more" : string.Empty)}.";
        }

        return text;
    }

    // The FileResolved findings of the source file and, when it was given and resolved from a bare name, the target file.
    private static AppliedChangeSummary WithMoveFindings(AppliedChangeSummary summary, WriteTargetPath source, WriteTargetPath? target)
    {
        var withSource = source.WithFinding(summary);
        return target is null ? withSource : target.WithFinding(withSource);
    }

    public async Task<SentinelCallToolResult<AppliedChangeSummary>> MoveMemberTool(ToolCallReason reason, string sourceFilePath, string sourceClassName, string[] memberNames, string targetClassName, string? targetFilePath = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                      // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, Dictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        var sourceWriteTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, sourceFilePath, cancellationToken);
        FilePathWrapper resolvedSourceFilePath = sourceWriteTarget.Path;
        try
        {
            if (memberNames == null || memberNames.Length == 0)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "memberNames is required and must be non-empty.")
                };
            }

            // A target that does not exist yet (a new class file) resolves to the requested path unchanged.
            var targetWriteTarget = string.IsNullOrEmpty(targetFilePath) ? null : await WriteTargetResolver.ResolveAsync(_workspaceManager, targetFilePath, cancellationToken);
            FilePathWrapper? resolvedTargetFilePath = targetWriteTarget?.Path;
            var result = await _memberMoveEngine.MoveMemberAsync(resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver);
            if (!autoStage)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = false,
                    SuccessData = WithMoveFindings(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, result.Changes, cancellationToken), null, result.Changes.Keys.ToList(), $"Move [{string.Join(", ", memberNames)}] from '{sourceClassName}' to '{targetClassName}'.", dryRun: false, diff: null, changedContent: result.Changes.Count == 0 ? null : result.Changes, validated: false), sourceWriteTarget, targetWriteTarget)
                };
            }

            // In MultiAgent mode another agent could edit the unresolved files between the steps of a multi-step
            // edit, so refuse before anything is written. dryRun is unchanged.
            if (!dryRun && AgentOperatingModeOptions.Effective == AgentOperatingMode.MultiAgent && result.PendingLedgerEntries is { Count: > 0 } multiAgentPending)
            {
                return UnresolvedCallSitesResult(multiAgentPending, "MultiAgent mode: a move that leaves call sites unresolved needs a multi-step edit, which is refused here, so nothing was written. ");
            }

            // Moved effects (see EditEffect) only for a real apply that removes the source member: a keep mode leaves a forwarder under the old name, so "moved" would be false for a later lookup.
            var recordMoved = !dryRun && oldMember == MoveMemberOldMember.remove && ToolCallContext.Current is not null
                ? await RecordMovedEffectAsync(resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, result.Changes, cancellationToken)
                : null;
            var apply = await ValidateAndApplyAsync(result.Changes, $"Move [{string.Join(", ", memberNames)}] from '{sourceClassName}' to '{targetClassName}'.", "MoveMember", dryRun, returnDiff, cancellationToken: cancellationToken, expectedEdits: result.AppliedEdits, recordEffects: recordMoved, createsFiles: true);
            if (apply.Error is not null)
            {
                // A collateral-change or EOL-change refusal is the real cause on its own (a step after the engine's edits
                // rewrote text they did not touch, or the write would flip line endings), so return it as-is rather than
                // let the unresolved-call-site hints below mask it.
                if (IsRefusalThatMustNotBeMasked(apply.Error.ErrorCode))
                {
                    return new SentinelCallToolResult<AppliedChangeSummary>
                    {
                        IsError = true,
                        ErrorData = apply.Error
                    };
                }

                // The compile-gate rejection is often just a symptom: the engine already knows
                // exactly which call sites it couldn't rewrite and why (BlockReason,
                // CandidatesInScope) - surface that instead of the raw compiler-error dump so the
                // caller can retry with a correct callSiteFixups entry rather than guessing.
                if (result.PendingLedgerEntries is { Count: > 0 } unresolvedEntries)
                {
                    var unresolvedResult = UnresolvedCallSitesResult(unresolvedEntries, string.Empty);
                    return unresolvedResult with { ErrorData = unresolvedResult.ErrorData! with { OtherData = apply.Error.OtherData } };
                }

                if (result.SkippedCallSites.Count > 0)
                {
                    var detail = string.Join("; ", result.SkippedCallSites.Select(s => $"{s.FilePath}:{s.LineNumber} ({s.Reason})"));
                    return new SentinelCallToolResult<AppliedChangeSummary>
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.UnresolvedCallSites, $"{result.SkippedCallSites.Count} call site(s) could not be automatically rewritten, so the move was rejected. Retry with callSiteFixups keyed \"FilePath:Line\" (the full path shown below) for each site, or \"FilePath:*\" / \"*\" to apply one value to every unresolved site in a file / everywhere.", detail, result.SkippedCallSites.Cast<object>().ToList()) { OtherData = apply.Error.OtherData }
                    };
                }

                // Raw compile-gate rejection. If caller-supplied fixups were applied and the errors sit
                // on the very lines those fixups rewrote, say so up front - otherwise the dump reads as
                // a compiler problem, not as "your fixup value is wrong".
                var rawError = callSiteFixups is { Count: > 0 } && apply.Error.ErrorCode != ToolErrorCode.EolChangeRefused ? AttributeValidationErrorsToCallSiteFixups(apply.Error, apply.Validation, result.AppliedFixups, _workspaceManager.GetSolutionRoot()) : apply.Error;
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = true,
                    ErrorData = rawError
                };
            }

            var summaryNote = $"Moved [{string.Join(", ", memberNames)}] from '{sourceClassName}' to '{targetClassName}'.";
            IReadOnlyList<RewrittenCallSite> rewrittenCallSites = result.RewrittenCallSites ?? [];
            var conversionFindings = (result.Notes ?? []).Select(n => new OtherDataItem("MoveMember", n, FindingSeverity.Caution))
                .Concat(rewrittenCallSites.Take(25).Select(r => new OtherDataItem("MoveMember", $"Rewrote same-class call {r.OldText} -> {r.NewText} ({r.FilePath}:{r.Line})", FindingSeverity.Caution)))
                .Concat(rewrittenCallSites.Count > 25 ? new[] { new OtherDataItem("MoveMember", $"+{rewrittenCallSites.Count - 25} more rewritten call sites", FindingSeverity.Caution) } : Array.Empty<OtherDataItem>())
                .ToList();
            // Ledger opened here, after the atomic apply above has actually landed - not inside
            // MoveInstanceMembersAsync, since IsBlocked would otherwise refuse that same apply's
            // own source/target file write (neither necessarily has an unresolved ledger entry for
            // itself). dryRun never opens a ledger: nothing was written, so there is nothing to track.
            if (!dryRun && result.PendingLedgerEntries is { Count: > 0 } pendingEntries)
            {
                var opened = ((IScopedOperationLedger)_workspaceManager).TryOpen(result.PendingLedgerOperationName ?? "MoveMember", pendingEntries, out var rejectionReason, apply.ChangeId);
                summaryNote += opened ? $" Opened a scoped operation ledger with {pendingEntries.Count} unresolved call site(s) - resolve them before making unrelated changes." : $" WARNING: {pendingEntries.Count} call site(s) could not be automatically rewritten, and a ledger could not be opened to track them ({rejectionReason}). Fix them manually: " + string.Join("; ", pendingEntries.Select(e => $"{Path.GetFileName(e.FilePath)}:{e.Line} ({e.BlockReason})"));
            }

            if (result.SkippedCallSites.Count > 0)
                summaryNote += $" {result.SkippedCallSites.Count} call site(s) could not be automatically rewritten and must be fixed manually: " + string.Join("; ", result.SkippedCallSites.Select(s => $"{Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})"));
            // Not wired into MemberChangedContentResult: this can touch 2-3 files (source, target,
            // and any rewritten call-site files) with no single "the new text" the way Member's
            // single-file operations do. The moved text is NOT echoed on a real apply or a dry run:
            // returnDiff defaults to false and AppliedChangeSummary drops ChangedContent unless
            // InlineOnApply is on. Fetch it via the largeResult handle (apply), or pass returnDiff: true.
            var moveSummary = WithMoveFindings(AppliedChangeSummary.From(apply, result.Changes.Keys.ToList(), summaryNote, changedContent: result.Changes, validated: true, editSpans: apply.DryRun ? AppliedEditSpan.FromEdits(result.AppliedEdits) : null), sourceWriteTarget, targetWriteTarget);
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = false,
                SuccessData = moveSummary with { OtherData = OtherDataItem.Merge(moveSummary.OtherData, conversionFindings) }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MoveMember failed for [{MemberNames}] in '{ClassName}'", string.Join(", ", memberNames ?? []), sourceClassName);
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "MoveMember")
            };
        }
    }

    // One name for the McpServerTool attribute, the apply operation name and the ToResultError context. ErrorPolicyIntentTable keys it by literal (Common cannot see this constant).
    private const string ExtractClassWithForwardersToolName = "ExtractClassWithForwarders";

    // Public and declared once so the tools class references it (a deviation from the two private tool-name constants above).
    public const string RetargetForwarderCallersToolName = "RetargetForwarderCallers";

    public async Task<SentinelCallToolResult<ExtractClassWithForwardersResult>> ExtractClassWithForwardersTool(ToolCallReason reason, string filePath, string className, string[] methodNames, string targetClassName, ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll, string? stripAttributes = null, bool dryRun = false, bool returnDiff = false, CancellationToken cancellationToken = default)
    {
        // No autoStage parameter: stage-then-apply is retired, so the change is always validated and applied (dryRun aside).
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            if (methodNames == null || methodNames.Length == 0)
            {
                return new SentinelCallToolResult<ExtractClassWithForwardersResult>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "methodNames is required and must be non-empty.")
                };
            }

            var extraction = await _extractionEngine.ExtractAsync(resolvedFilePath, className, methodNames, targetClassName, errorPolicy, cancellationToken, stripAttributes);
            var changes = extraction.Changes;
            var note = $"Extracted [{string.Join(", ", methodNames)}] from '{className}' into '{targetClassName}', leaving forwarders in '{className}'.";
            var apply = await ValidateAndApplyAsync(changes, note, ExtractClassWithForwardersToolName, dryRun, returnDiff, cancellationToken: cancellationToken, createsFiles: true);
            if (apply.Error is not null)
            {
                return new SentinelCallToolResult<ExtractClassWithForwardersResult>()
                {
                    IsError = true,
                    ErrorData = apply.Error
                };
            }

            return new SentinelCallToolResult<ExtractClassWithForwardersResult>()
            {
                IsError = false,
                SuccessData = new ExtractClassWithForwardersResult
                {
                    Applied = AppliedChangeSummary.From(apply, changes.Keys.ToList(), note, changedContent: changes, validated: true, editSpans: null),
                    Warnings = extraction.Warnings
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{ToolName} failed for [{MethodNames}] in '{ClassName}'", ExtractClassWithForwardersToolName, string.Join(", ", methodNames ?? []), className);
            return new SentinelCallToolResult<ExtractClassWithForwardersResult>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, ExtractClassWithForwardersToolName)
            };
        }
    }

    public async Task<SentinelCallToolResult<RetargetForwarderCallersResult>> RetargetForwarderCallersTool(ToolCallReason reason, string filePath, string className, string[]? memberNames = null, Dictionary<string, string>? callSiteFixups = null, Dictionary<string, string>? introduceInitializers = null, bool removeForwarders = false, bool dryRun = false, bool returnDiff = false, CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            // Partial application is the default: unresolved sites are listed in Unresolved, never returned as an error.
            var result = await _forwarderRetargetEngine.RetargetAsync(resolvedFilePath, className, memberNames, callSiteFixups, introduceInitializers, removeForwarders, cancellationToken);
            var changes = result.Changes;
            var note = $"Retargeted {result.Retargeted.Count} call site(s) of forwarders in '{className}'; {result.Unresolved.Count} unresolved.";
            var apply = await ValidateAndApplyAsync(changes, note, RetargetForwarderCallersToolName, dryRun, returnDiff, cancellationToken: cancellationToken);
            if (apply.Error is not null)
            {
                return new SentinelCallToolResult<RetargetForwarderCallersResult>()
                {
                    IsError = true,
                    ErrorData = apply.Error
                };
            }

            return new SentinelCallToolResult<RetargetForwarderCallersResult>()
            {
                IsError = false,
                SuccessData = new RetargetForwarderCallersResult
                {
                    Applied = AppliedChangeSummary.From(apply, changes.Keys.ToList(), note, changedContent: changes, validated: true, editSpans: null),
                    Retargeted = result.Retargeted,
                    Unresolved = result.Unresolved,
                    Forwarders = result.Forwarders,
                    IntroducedFields = result.IntroducedFields,
                    RemovedHolderFields = result.RemovedHolderFields,
                    RefusedMembers = result.RefusedMembers
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{ToolName} failed for '{ClassName}'", RetargetForwarderCallersToolName, className);
            return new SentinelCallToolResult<RetargetForwarderCallersResult>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, RetargetForwarderCallersToolName)
            };
        }
    }
}
