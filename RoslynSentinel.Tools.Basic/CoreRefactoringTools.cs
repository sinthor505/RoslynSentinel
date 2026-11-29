using System.ComponentModel;

using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Wire-shape input for one entry in <c>ChangeSignatureTool</c>'s <c>parameters</c> array. Flat and
/// nullable-field-based (rather than a polymorphic/discriminated-union shape) so the emitted MCP
/// JSON schema stays a plain object schema an agent can construct directly: pass
/// <paramref name = "originalIndex"/> alone to keep an existing parameter at this new position, or
/// omit it and pass <paramref name = "name"/>/<paramref name = "type"/>/<paramref name = "defaultValue"/>
/// to insert a brand-new parameter here (its default value is also the literal fill-in argument
/// inserted at every existing call site).
/// </summary>
public sealed record ChangeSignatureParameterInput(int? originalIndex = null, string? name = null, string? type = null, string? defaultValue = null);

/// <summary>
/// The refactoring tools every flavor serves (ChangeSignature, MoveMember, MoveAllTypesToFiles), promoted out of
/// <c>AdvancedRefactoringTools</c> so they need nothing from the Advanced engines (slice 1 of the core split).
/// </summary>
[McpServerToolType]
public class CoreRefactoringTools
{
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly MemberRefactoringEngine _memberRefactoringEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly MemberExtractionEngine _extractionEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly ILogger _logger;
    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public CoreRefactoringTools(IWorkspaceManager workspaceManager)
    {
        _validationEngine = new ValidationEngine(workspaceManager);
        _symbolNavigationEngine = new SymbolNavigationEngine(workspaceManager, NullLogger<SymbolNavigationEngine>.Instance, isCallable: null); // null predicate: every tool callable (no ActiveToolSurface on this convenience path)
        _refactoringEngine = new BasicRefactoringEngine(workspaceManager);
        _memberRefactoringEngine = new MemberRefactoringEngine(workspaceManager, _symbolNavigationEngine, _validationEngine);
        _extractionEngine = new MemberExtractionEngine(workspaceManager);
        _workspaceManager = workspaceManager;
        _logger = NullLogger<CoreRefactoringTools>.Instance;
    }

    public CoreRefactoringTools(BasicRefactoringEngine refactoringEngine, MemberRefactoringEngine memberRefactoringEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ValidationEngine validationEngine, ILogger<CoreRefactoringTools> logger, ActiveToolSurface? activeToolSurface = null, MemberExtractionEngine? extractionEngine = null)
    {
        _activeToolSurface = activeToolSurface;
        // Optional and trailing so existing construction sites stay unchanged; a host that does not pass the engine gets one built from the workspace manager.
        _extractionEngine = extractionEngine ?? new MemberExtractionEngine(workspaceManager);
        _refactoringEngine = refactoringEngine;
        _memberRefactoringEngine = memberRefactoringEngine;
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
    private Task<ApplyOutcome> ValidateAndApplyAsync(Dictionary<FilePathWrapper, string> changes, string description, string operationName, bool dryRun = false, bool returnDiff = false, IProgress<EngineProgress>? progress = default, IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default, IReadOnlyCollection<FilePathWrapper>? deletePaths = null, IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null, Action? recordEffects = null) => ValidateAndApplyHelper.ValidateAndApplyAsync(_validationEngine, _workspaceManager, _logger, changes, operationName, dryRun, returnDiff, progress, removePaths, cancellationToken: cancellationToken, deletePaths, describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable), expectedEdits: expectedEdits, describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface, removePaths, deletePaths), recordEffects: recordEffects);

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
    private async Task<Action> RecordSignatureChangedEffectAsync(FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, bool isConstructor, CancellationToken cancellationToken)
    {
        // READCHOKEPOINT-CAST: the committed solution still holds the old signature (read before the apply).
        var committed = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (display, docId, simpleName) = await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, methodName, containerName: null, contextSnippet, lineBefore, lineAfter, cancellationToken);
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
    /// The ChangeSignature summary sentence, worded from what the new parameter list does to the old one: "Adds", "Removes" and/or "Reorders" (a new entry is an add;
    /// an existing parameter missing from the list is a remove; kept parameters out of ascending index order is a reorder). Falls back to "Changes" when none of
    /// those is detectable, e.g. the declaration could not be read.
    /// </summary>
    private static string DescribeSignatureChange(string methodName, IReadOnlyList<SignatureParameterSpec> specs, (int ParameterCount, bool IsConstructor, IReadOnlyList<(string Type, string Name)> Parameters)? targetShape, string fileName)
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
    /// A refusal for a ChangeSignature list that the engine would accept but that does not do what it says, or null when the list is fine. Two cases: an entry with
    /// originalIndex that also carries a type or name differing from the existing parameter at that index (ChangeSignature keeps that parameter's type and name, so the
    /// request would be silently dropped); and a list that equals the current parameters exactly (nothing would change). A missing/empty type or name, or one equal to
    /// the existing (type compared ignoring whitespace), is not a difference.
    /// </summary>
    private static ResultError? RefuseUnchangeableParameterList(IReadOnlyList<ChangeSignatureParameterInput> entries, IReadOnlyList<(string Type, string Name)> existing)
    {
        static string WithoutWhitespace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.originalIndex is not int index || index < 0 || index >= existing.Count)
            {
                continue;
            }

            var current = existing[index];
            var typeDiffers = !string.IsNullOrWhiteSpace(entry.type) && WithoutWhitespace(entry.type) != WithoutWhitespace(current.Type);
            var nameDiffers = !string.IsNullOrWhiteSpace(entry.name) && entry.name.Trim() != current.Name;
            if (!typeDiffers && !nameDiffers)
            {
                continue;
            }

            var asks = typeDiffers && nameDiffers ? $"type {entry.type} / name {entry.name}" : typeDiffers ? $"type {entry.type}" : $"name {entry.name}";
            return new ResultError(ToolErrorCode.InvalidArgument, $"ChangeSignature keeps an existing parameter's type and name; entry {i} (0-based) has originalIndex {index} and asks for {asks}, the existing parameter is {current.Type} {current.Name}. Options: edit the declaration and its uses in one ReplaceSnippet batchEdits call (one item per declaration or use); Member replace edits a single declaration.");
        }

        var isIdentity = entries.Count == existing.Count && entries.Select((entry, position) => entry.originalIndex == position).All(same => same);
        return isIdentity
            ? new ResultError(ToolErrorCode.InvalidArgument, $"The requested parameter list equals the current one ({existing.Count} parameter(s), same order, none added or removed), so nothing would change. Option: pass the changed list - reorder the originalIndex entries, omit an originalIndex to remove that parameter, or add a {{name, type, defaultValue}} entry.")
            : null;
    }

    [McpServerTool(Name = "ChangeSignature")]
    [Produces(DataTag.ResultOnly)]
    [Description("Reorders, adds, or removes method parameters and updates all call sites solution-wide. Refuses across an interface/implementer boundary - edit each side directly. Cannot change an existing parameter's type or name.")]
    public async Task<SentinelCallToolResult<AppliedChangeSummary>> ChangeSignatureTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [Description("The desired end-state parameter list, in order. Each entry is {originalIndex: N} to keep an existing 0-based-index parameter, or {name, type, defaultValue} to insert a new one. Omit an originalIndex to remove that parameter.")][ExternalInputRequired(DataTag.Order, required: true)] ChangeSignatureParameterInput[] parameters, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          // [ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, [Description(ToolParams.ContextSnippet)] string? contextSnippet = null, [Description(ToolParams.LineBefore)] string? lineBefore = null, [Description(ToolParams.LineAfter)] string? lineAfter = null, [Description("auto (default): old signature removed if every caller migrates, else kept as an [Obsolete] wrapper and the remaining callers listed. remove: refuses if any caller cannot migrate. keepAsDeprecatedWrapper: always keep. No wrapper (refused) for virtual/override/abstract/interface members, identical parameter types.")] ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var specs = new List<SignatureParameterSpec>();
            foreach (var p in parameters)
            {
                // TODO A doc-comment cref to the method blocks the call as "not a simple invocation" (192009-439 T4)
                if (p.originalIndex is int idx)
                {
                    specs.Add(new ExistingParameterSpec(idx));
                }
                // With oldSignature auto or keepAsDeprecatedWrapper a new parameter without a defaultValue is passed through so the engine refuses it with its own explanation (the call sites and the wrapper have nothing to pass).
                else if (!string.IsNullOrEmpty(p.name) && !string.IsNullOrEmpty(p.type) && (!string.IsNullOrEmpty(p.defaultValue) || oldSignature != ChangeSignatureOldSignature.remove))
                {
                    specs.Add(new NewParameterSpec(p.name, p.type, p.defaultValue ?? string.Empty));
                }
                else
                {
                    return new SentinelCallToolResult<AppliedChangeSummary>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "Each parameters entry must set either originalIndex (to keep an existing parameter), or all of name/type/defaultValue (to insert a new one).")
                    };
                }
            }

            var result = await _refactoringEngine.ChangeSignatureAsync(resolvedFilePath, methodName, specs, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken, oldSignature: oldSignature);
            if (result.Error is not null)
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = true,
                    ErrorData = new ResultError(result.Code!, result.Error)
                };
            var changes = result.Changes;
            // Read before ValidateAndApplyAsync writes: after an apply the committed declaration already has the new parameter list.
            var targetShape = await _refactoringEngine.GetChangeSignatureTargetShapeAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            // Nothing is written yet: the engine only computed the change set, so a refusal here leaves every file as it was (dry run and apply alike).
            if (targetShape is { } shapeForRefusal && RefuseUnchangeableParameterList(parameters, shapeForRefusal.Parameters) is { } unchangeableRefusal)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = true,
                    ErrorData = unchangeableRefusal
                };
            }

            // Reflection-style construction (ActivatorUtilities.CreateInstance and friends) compiles after a constructor change and fails at runtime: a Caution per site, in every outcome mode.
            var reflectiveSites = result.ReflectiveConstructionSites ?? [];
            var reflectiveFindings = reflectiveSites.Take(25)
                .Select(s => new Finding("ChangeSignature", $"{s.Reason}: check {Path.GetFileName(s.FilePath)}:{s.LineNumber}", FindingSeverity.Caution))
                .ToList();
            if (reflectiveSites.Count > 25)
            {
                reflectiveFindings.Add(new Finding("ChangeSignature", $"Reflective construction listing capped at 25: {reflectiveSites.Count} site(s) in total.", FindingSeverity.Caution));
            }

            if (!autoStage)
            {
                var noStageSummaryNote = DescribeSignatureChange(methodName, specs, targetShape, Path.GetFileName(resolvedFilePath));
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = false,
                    Findings = reflectiveFindings,
                    SuccessData = AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), null, changes.Keys.ToList(), noStageSummaryNote, dryRun: false, diff: null, changedContent: changes, validated: false)
                };
            }

            var recordSignatureChanged = !dryRun && ToolCallContext.Current is not null
                ? await RecordSignatureChangedEffectAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, targetShape is { IsConstructor: true }, cancellationToken)
                : null;
            var apply = await ValidateAndApplyAsync(changes, $"Change signature of method '{methodName}'.", "ChangeSignature", dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: recordSignatureChanged);
            if (apply.Error is not null)
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = true,
                    ErrorData = apply.Error
                };
            var summaryNote = DescribeSignatureChange(methodName, specs, targetShape, Path.GetFileName(resolvedFilePath));
            var wrapperFindings = new List<Finding>();
            if (result.OldSignatureOutcome == ChangeSignatureOldSignature.remove)
            {
                // The outcome is stated for remove too (and for auto resolved to remove): the caller must not have to infer it from a missing wrapper.
                summaryNote += " Old signature removed: every caller was migrated.";
            }

            if (result.WrapperSignature is not null)
            {
                if (oldSignature == ChangeSignatureOldSignature.auto)
                {
                    wrapperFindings.Add(new Finding("ChangeSignature", $"oldSignature auto kept the old signature as an [Obsolete] wrapper because {result.SkippedCallSites.Count} call site(s) could not be migrated; the compiler (CS0618) lists them.", FindingSeverity.Caution));
                }

                // Wrapper mode: say which call sites moved to the new signature and which stay on the deprecated wrapper.
                IReadOnlyList<RewrittenCallSite> migrated = result.MigratedCallSites ?? [];
                var leftOnWrapper = result.SkippedCallSites;
                summaryNote = $"Changed '{methodName}' to {result.ReplacementSignature} in {Path.GetFileName(resolvedFilePath)}; migrated {migrated.Count} call site(s); kept {result.WrapperSignature} as an [Obsolete] wrapper"
                    + (leftOnWrapper.Count > 0
                        ? $", still used by {leftOnWrapper.Count} call site(s) left on it: " + string.Join("; ", leftOnWrapper.Take(10).Select(s => $"{Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})")) + (leftOnWrapper.Count > 10 ? $"; +{leftOnWrapper.Count - 10} more" : string.Empty)
                        : ", with no call site left on it (callers outside the solution still compile)")
                    + ".";
                wrapperFindings.AddRange(leftOnWrapper.Take(25).Select(s => new Finding("ChangeSignature", $"Left on deprecated wrapper {result.WrapperSignature}: {Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})", FindingSeverity.Caution)));
                wrapperFindings.AddRange(migrated.Take(25).Select(m => new Finding("ChangeSignature", $"Migrated {m.OldText} -> {m.NewText} ({Path.GetFileName(m.FilePath)}:{m.Line})")));
                if (leftOnWrapper.Count > 25 || migrated.Count > 25)
                {
                    wrapperFindings.Add(new Finding("ChangeSignature", $"Listing capped at 25 per kind: {migrated.Count} migrated, {leftOnWrapper.Count} left on the wrapper."));
                }
            }

            wrapperFindings.AddRange(reflectiveFindings);
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = false,
                Findings = wrapperFindings,
                SuccessData = AppliedChangeSummary.From(apply, changes.Keys.ToList(), summaryNote, changedContent: changes, validated: true)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChangeSignature failed for '{MethodName}' in '{FilePathWrapper}'", methodName, resolvedFilePath);
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ChangeSignature")
            };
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
        var apply = await ValidateAndApplyAsync(changes, description, "MoveAllTypesToFiles", dryRun, returnDiff, cancellationToken: cancellationToken);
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

    [McpServerTool(Name = "MoveAllTypesToFiles")]
    [Produces(DataTag.Report)]
    [Description("Moves secondary types out of a file into their own files.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: target is required for scope=file (a file path) and scope=project (a project name); ignored for scope=solution. Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> MoveAllTypesToFilesTool([Description(ToolParams.Reason)] ToolCallReason reason, [ExternalInputRequired(DataTag.Scope)] ToolScope scope, [Description("Required for scope=file/project (path or project name).")][ExternalInputRequired(DataTag.SourceFilepath), ExternalInputRequired(DataTag.ProjectName)] string? target = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                         // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage)] bool autoStage = true,
    [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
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

    [McpServerTool(Name = "ChangeNamespace")]
    [Produces(DataTag.ResultOnly)]
    [Description("Changes the namespace of a file's types (a folder: every .cs under it, subfolders included, no globs): moves the namespace declaration and rewrites every reference to the types, in one build check, undoable via UndoChange. One target namespace per call: pass newNamespace, or matchFolder true for the namespace the folder path gives. A partial type needs all its parts in the set.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: exactly one of newNamespace and matchFolder=true must be supplied (newNamespace names one namespace for every file; matchFolder derives it from the folder path). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<AppliedChangeSummary>> ChangeNamespaceTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("A .cs file, or a folder: every .cs file under it is changed. No globs.")][Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("The namespace to give every file. Exactly one of newNamespace and matchFolder.")] string? newNamespace = null, [Description("true = each file gets the namespace its folder path gives (project root namespace plus folders); every file must expect the same one. Exactly one of newNamespace and matchFolder.")] bool matchFolder = false, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, CancellationToken cancellationToken = default)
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
            var facts = plan.Facts.Select(fact => new Finding("ChangeNamespace", fact, FindingSeverity.Info)).ToList();
            if (plan.Files.Count == 0)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>
                {
                    IsError = false,
                    SuccessData = AppliedChangeSummary.From(lineChanges: null, findings: facts, affectedFiles: [], description: "No file changed: every file already declares the target namespace, and no other file referenced its types.", dryRun: dryRun),
                    Findings = facts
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
            var apply = await ValidateAndApplyHelper.ValidateAndApplyAsync(
                _validationEngine, _workspaceManager, _logger, changes, "change_namespace",
                dryRun: dryRun,
                cancellationToken: cancellationToken,
                verbatim: true,
                describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable),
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
            return new SentinelCallToolResult<AppliedChangeSummary>
            {
                IsError = false,
                SuccessData = AppliedChangeSummary.From(apply, affectedFiles, description),
                Findings = (apply.Findings ?? []).Concat(facts).ToList()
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

    [McpServerTool(Name = "MoveMember")]
    [Produces(DataTag.ResultOnly)]
    [Description("Moves methods/properties/fields from one class to another as a single atomic change, rewriting call sites.")]
    public async Task<SentinelCallToolResult<AppliedChangeSummary>> MoveMemberTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName, required: true)] string className, [Description("Members to move. Overloaded method: pass its signature, e.g. \"Save(int)\"; a bare overloaded name is refused.")][Consumes(DataTag.SymbolName, required: true)] string[] memberNames, [Description("Existing base type: members are pulled up. Other existing class: members move as-is (receivers rewritten per callSiteFixups). Existing STATIC class: stateless instance members become static and callers use 'Target.Member'. Unknown name: creates a new class.")][ExternalInputRequired(DataTag.ClassName, required: true)] string targetClassName, [Description("Narrows which class named targetClassName to use, if ambiguous.")][ExternalInputRequired(DataTag.SourceFilepath)] string? targetFilepath = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, [Description("Auto-rewrites unambiguous call sites when moving instance members. Set false to require manual resolution via callSiteFixups.")] bool autoResolveCallSites = true, [Description("Resolves call sites autoResolveCallSites could not. Key: \"FilePath:Line\", \"FilePath:*\" (every unresolved site in that file) or \"*\" (every unresolved site); an exact line beats FilePath:*, which beats *. Value: a receiver expression (e.g. \"_target\" or \"new Target(_dep, _config)\" - pass ALL constructor arguments), or \"new\" = zero-argument 'new Target()' only.")] Dictionary<string, string>? callSiteFixups = null, [Description("Instance moves only: maps a private field of the source class that the moved members use to an existing target field of the same or a convertible type, e.g. {\"_readNav\":\"_impl\"}. Moved bodies are rewritten to the target field; the source field stays.")] Dictionary<string, string>? fieldMap = null, [Description("After the move: remove (default) deletes the source member; keepDelegator leaves a forwarder; keepAsDeprecatedWrapper leaves an [Obsolete] forwarder. Keep modes do not rewrite callers and are refused for properties, fields, nested types, extension, virtual, abstract, override or interface members, base-type pull-up and partial classes.")] MoveMemberOldMember oldMember = MoveMemberOldMember.remove, [Description("Keep modes on an instance move only: a receiver expression valid inside the source class that the forwarder calls through, e.g. _impl. Omit to use the single target-typed field. Refused with remove or a static move.")] string? forwarderReceiver = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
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

            FilePathWrapper? targetFilePath = string.IsNullOrEmpty(targetFilepath) ? (FilePathWrapper?)null : _workspaceManager.ResolveFromWire(targetFilepath);
            var result = await _memberRefactoringEngine.MoveMemberAsync(resolvedFilePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver);
            if (!autoStage)
            {
                return new SentinelCallToolResult<AppliedChangeSummary>()
                {
                    IsError = false,
                    SuccessData = AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, result.Changes, cancellationToken), null, result.Changes.Keys.ToList(), $"Move [{string.Join(", ", memberNames)}] from '{className}' to '{targetClassName}'.", dryRun: false, diff: null, changedContent: result.Changes.Count == 0 ? null : result.Changes, validated: false)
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
                ? await RecordMovedEffectAsync(resolvedFilePath, className, memberNames, targetClassName, targetFilePath, result.Changes, cancellationToken)
                : null;
            var apply = await ValidateAndApplyAsync(result.Changes, $"Move [{string.Join(", ", memberNames)}] from '{className}' to '{targetClassName}'.", "MoveMember", dryRun, returnDiff, cancellationToken: cancellationToken, expectedEdits: result.AppliedEdits, recordEffects: recordMoved);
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
                    return unresolvedResult with { ErrorData = unresolvedResult.ErrorData! with { Findings = apply.Error.Findings } };
                }

                if (result.SkippedCallSites.Count > 0)
                {
                    var detail = string.Join("; ", result.SkippedCallSites.Select(s => $"{s.FilePath}:{s.LineNumber} ({s.Reason})"));
                    return new SentinelCallToolResult<AppliedChangeSummary>
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.UnresolvedCallSites, $"{result.SkippedCallSites.Count} call site(s) could not be automatically rewritten, so the move was rejected. Retry with callSiteFixups keyed \"FilePath:Line\" (the full path shown below) for each site, or \"FilePath:*\" / \"*\" to apply one value to every unresolved site in a file / everywhere.", detail, result.SkippedCallSites.Cast<object>().ToList()) { Findings = apply.Error.Findings }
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

            var summaryNote = $"Moved [{string.Join(", ", memberNames)}] from '{className}' to '{targetClassName}'.";
            IReadOnlyList<RewrittenCallSite> rewrittenCallSites = result.RewrittenCallSites ?? [];
            var conversionFindings = (result.Notes ?? []).Select(n => new Finding("MoveMember", n, FindingSeverity.Caution))
                .Concat(rewrittenCallSites.Take(25).Select(r => new Finding("MoveMember", $"Rewrote same-class call {r.OldText} -> {r.NewText} ({r.FilePath}:{r.Line})", FindingSeverity.Caution)))
                .Concat(rewrittenCallSites.Count > 25 ? new[] { new Finding("MoveMember", $"+{rewrittenCallSites.Count - 25} more rewritten call sites", FindingSeverity.Caution) } : Array.Empty<Finding>())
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
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = false,
                Findings = conversionFindings,
                SuccessData = AppliedChangeSummary.From(apply, result.Changes.Keys.ToList(), summaryNote, changedContent: result.Changes, validated: true, editSpans: apply.DryRun ? AppliedEditSpan.FromEdits(result.AppliedEdits) : null)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MoveMember failed for [{MemberNames}] in '{ClassName}'", string.Join(", ", memberNames ?? []), className);
            return new SentinelCallToolResult<AppliedChangeSummary>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "MoveMember")
            };
        }
    }

    // One name for the McpServerTool attribute, the apply operation name and the ToResultError context. ErrorPolicyIntentTable keys it by literal (Common cannot see this constant).
    private const string ExtractClassWithForwardersToolName = "ExtractClassWithForwarders";

    [McpServerTool(Name = ExtractClassWithForwardersToolName)]
    [Produces(DataTag.ResultOnly)]
    [Description("Extracts methods of a class into a new class and leaves forwarders in the source, keeping its public surface. The source keeps the signatures, so callers stay unchanged.")]
    public async Task<SentinelCallToolResult<ExtractClassWithForwardersResult>> ExtractClassWithForwardersTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName, required: true)] string className, [Description("Method names; every overload of a name is extracted.")][Consumes(DataTag.SymbolName, required: true)] string[] methodNames, [Description("Name of the new class; it must not exist yet.")][ExternalInputRequired(DataTag.ClassName, required: true)] string targetClassName, [Description("rejectAll (default): refuse the whole extraction if any listed method is refused. keepValid: extract the methods that can be and report the rest.")] ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll, [Description("Comma-separated attribute names (with or without the Attribute suffix) removed from the new class's methods and their parameters, besides the MCP tool attributes that are always removed. The source class keeps all its attributes.")] string? stripAttributes = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, CancellationToken cancellationToken = default)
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
            var apply = await ValidateAndApplyAsync(changes, note, ExtractClassWithForwardersToolName, dryRun, returnDiff, cancellationToken: cancellationToken);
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
}
