using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.NamespaceEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Services.Core.WorkspaceManagement;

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
    private readonly ChangeSignatureEngine _changeSignatureEngine;
    private readonly ForwarderRetargetEngine _forwarderRetargetEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;
    private readonly StructuralRefinementEngine _structuralRefinementEngine;

    public CoreRefactoringService(BasicRefactoringEngine refactoringEngine, MemberMoveEngine memberMoveEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ValidationEngine validationEngine, ILogger logger, ValidateAndApplyService validateAndApply, StructuralRefinementEngine structuralRefinementEngine, MemberExtractionEngine? extractionEngine = null, ForwarderRetargetEngine? forwarderRetargetEngine = null, ChangeSignatureEngine? changeSignatureEngine = null)
    {
        _validateAndApply = validateAndApply;
        _structuralRefinementEngine = structuralRefinementEngine;
        // Optional and trailing so existing construction sites stay unchanged; a host that does not pass the engine gets one built from the workspace manager.
        _extractionEngine = extractionEngine ?? new MemberExtractionEngine(workspaceManager);
        // Optional and trailing like the engines above, so existing construction sites stay unchanged.
        _forwarderRetargetEngine = forwarderRetargetEngine ?? new ForwarderRetargetEngine(workspaceManager);
        // Optional and trailing like the engines above, so existing construction sites stay unchanged.
        _changeSignatureEngine = changeSignatureEngine ?? new ChangeSignatureEngine(workspaceManager);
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
    private Task<ApplyOutcome> ValidateAndApplyAsync(Dictionary<FilePathWrapper, string> changes, string description, string operationName, bool dryRun = false, bool returnDiff = false, IProgress<EngineProgress>? progress = default, IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default, IReadOnlyCollection<FilePathWrapper>? deletePaths = null, IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? expectedEdits = null, Action? recordEffects = null, bool createsFiles = false) => _validateAndApply.ValidateAndApplyAsync(_validationEngine, _workspaceManager, _logger, changes, operationName, dryRun, returnDiff, progress, removePaths, cancellationToken: cancellationToken, deletePaths, describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList()), expectedEdits: expectedEdits, describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, removePaths, deletePaths), recordEffects: recordEffects, createsFiles: createsFiles);

    // Edit effect emitter for MoveMember (see EditEffect). Returns the hook ValidateAndApplyHelper runs just before the write chokepoint, so the
    // effects are recorded only for a real apply and committed only if the write stands. Facts are gathered before the write, while the committed
    // solution still holds the moved declarations: per moved member its container-qualified display name (the old container) and doc id, and for
    // all of them the target type and the file that declares it after the move.
    private Task<Action> RecordMovedEffectAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath, IReadOnlyDictionary<FilePathWrapper, string> changes, CancellationToken cancellationToken) =>
        EditEffectEmitters.MovedAsync(_workspaceManager, filePath, className, memberNames, targetClassName, MoveEditEffectFacts.FindTargetFile(changes, targetClassName, targetFilePath, filePath), cancellationToken);

    // Edit effect emitter for ChangeSignature (see EditEffect), same hook shape as RecordMovedEffectAsync. Resolves the target with the call's own
    // snippets before the write: container-qualified display name, doc id and the declaring file. Recorded as a plain "changed the signature of" fact.
    private Task<Action> RecordSignatureChangedEffectAsync(FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, bool isConstructor, CancellationToken cancellationToken, string? containerName) =>
        EditEffectEmitters.SignatureChangedAsync(_workspaceManager, filePath, methodName, contextSnippet, lineBefore, lineAfter, isConstructor, cancellationToken, containerName);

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
    internal static bool IsRefusalThatMustNotBeMasked(string errorCode) =>
        errorCode is FailureCode.CollateralChangeRefused or FailureCode.EolChangeRefused or FailureCode.WriteGuardFailed;

    // The one statement every UnresolvedCallSites refusal and group carries; the ready retries are facts.
    private const string UnresolvedCallSitesStatement = "Methods only can keep a forwarder; a new target class leaves callers on forwarders; callSiteFixups keys are \"FilePath:Line\" with the literal path listed.";

    // At most this many sites get their own callSiteFixups key in the retry; above it the retry names "*".
    private const int MaxFixupRetryKeys = 10;

    /// <summary>
    /// The retries of an UnresolvedCallSites refusal. The forwarding modes are offered only when a keep-mode move of the same members
    /// passes in memory (nothing is written), so neither is offered where it would certainly be refused; the refusal then comes back as the note.
    /// </summary>
    private async Task<(IReadOnlyList<IEngineHint> Retries, string Note)> UnresolvedCallSiteRetriesAsync(IReadOnlyList<(string FilePath, int Line)> sites, FilePathWrapper sourceFilePath, string sourceClassName, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath, Dictionary<string, string>? callSiteFixups, Dictionary<string, string>? fieldMap, string? forwarderReceiver, bool createStaticTarget, CancellationToken cancellationToken)
    {
        var retries = new List<IEngineHint>();
        var note = string.Empty;
        try
        {
            await _memberMoveEngine.MoveMemberAsync(sourceFilePath, sourceClassName, memberNames, targetClassName, targetFilePath, cancellationToken, true, null, fieldMap, MoveMemberOldMember.keepAsDeprecatedWrapper, forwarderReceiver, createStaticTarget);
            foreach (var mode in new[] { UnresolvedSitesMode.introduceThenForward, UnresolvedSitesMode.forwardUnresolved })
            {
                // A forwarding mode does not combine with a keep oldMember or with autoResolveCallSites false, so both go.
                retries.Add(new RetryInputsHint(new Dictionary<string, string> { ["unresolvedSites"] = mode.ToString() }, ["oldMember", "autoResolveCallSites"]));
            }
        }
        catch (SentinelException refusal)
        {
            note = $" A forwarding unresolvedSites mode would be refused for this move: {refusal.Message}";
        }

        var fixups = new Dictionary<string, string>(callSiteFixups ?? new Dictionary<string, string>());
        if (sites.Count > MaxFixupRetryKeys)
        {
            fixups["*"] = "<receiver expression>";
        }
        else
        {
            foreach (var site in sites)
            {
                fixups[$"{site.FilePath}:{site.Line}"] = "<receiver expression>";
            }
        }

        retries.Add(SetInput("callSiteFixups", System.Text.Json.JsonSerializer.Serialize(fixups, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
        return (retries, note);
    }

    /// <summary>The caller's own call with one input set.</summary>
    private static RetryInputsHint SetInput(string name, string value) => new(new Dictionary<string, string> { [name] = value }, []);

    /// <summary>
    /// Builds the UnresolvedCallSites refusal for a move whose call sites the engine could not rewrite.
    /// messagePrefix is prepended to the standard message (empty for the default refusal).
    /// </summary>
    private static ResultError UnresolvedCallSitesError(IReadOnlyList<CallSiteLedgerEntry> unresolvedEntries, string messagePrefix, IReadOnlyList<IEngineHint> retries, string forwardingNote)
    {
        // StructuredDetail groups the sites by file. Each group's FilePath is the full path, verbatim: it is the
        // literal callSiteFixups key MoveInstanceMembersAsync matches against ("{row.FilePath}:{row.Line}") - a bare
        // filename here would silently never match.
        var siteCount = unresolvedEntries.Count;
        var fileCount = unresolvedEntries.Select(e => e.FilePath).Distinct().Count();
        var structuredDetail = UnresolvedCallSiteGroups.FromLedgerEntries(unresolvedEntries, UnresolvedCallSitesStatement).Cast<object>().ToList();
        return new ResultError(FailureCode.UnresolvedCallSites, messagePrefix + $"{siteCount} call site(s) in {fileCount} file(s) could not be automatically rewritten, so the move was rejected. " + UnresolvedCallSitesStatement + forwardingNote, $"{siteCount} call site(s) in {fileCount} file(s); see structuredDetail", structuredDetail) { Facts = retries };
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
    private static InvalidArgumentException? RefuseTypeChange(IReadOnlyList<ChangeSignatureParameterInput> entries, IReadOnlyList<MethodParameterInfo> existing)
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

            return new InvalidArgumentException($"ChangeSignature keeps an existing parameter's type; entry {i} (0-based) has originalIndex {index} and asks for type {entry.Type}, the existing parameter is {current.ParamType} {current.ParamName}. A type change needs the declaration and every use edited together in one write; editing one declaration alone leaves the uses behind.")
            {
                Facts = [new BatchEditHint()]
            };
        }

        return null;
    }

    /// <summary>A refusal for a list that equals the current parameters exactly (nothing would change), or null.</summary>
    private static InvalidArgumentException? RefuseIdentityList(IReadOnlyList<ChangeSignatureParameterInput> entries, int parameterCount)
    {
        var isIdentity = entries.Count == parameterCount && entries.Select((entry, position) => entry.OriginalIndex == position).All(same => same);
        return isIdentity
            ? new InvalidArgumentException($"The requested parameter list equals the current one ({parameterCount} parameter(s), same order, none added or removed), so nothing would change. Option: pass the changed list - reorder the originalIndex entries, omit an originalIndex to remove that parameter, or add a {{name, type, defaultValue}} entry.")
            : null;
    }

    /// <summary>A refusal for a kept entry whose name is not a C# identifier (a leading @ is allowed), or null.</summary>
    private static InvalidArgumentException? RefuseInvalidParameterName(IReadOnlyList<ChangeSignatureParameterInput> entries)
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
                return new InvalidArgumentException(ChangeSignatureToolMessages.InvalidName(i, index, trimmed));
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
            views.Add(new RenamedParameterMentions(oldName, ResidualMentionSummarizer.Summarize(found, oldName, detailResultId)));
        }

        return views.Count == 0 ? null : views;
    }

    public async Task<ChangeSignatureView> ChangeSignatureTool(ToolCallReason reason, string filePath, string methodName, ChangeSignatureParameterInput[] parameters, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                      // [ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto, // RequestContext<CallToolRequestParams> requestParams = null,
    string? containerName = null, CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper resolvedFilePath = writeTarget.Path;
        // Refused for a dry run too: its result also claims that every caller was migrated.
        await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        var signatureEntry = SignatureEntries.TrySplitSignature(methodName, out var bareName);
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
                throw new InvalidArgumentException("Each parameters entry must set either originalIndex (to keep an existing parameter), or all of name/type/defaultValue (to insert a new one).");
            }
        }

        // A kept entry with a name may be a rename, and one with a type may be a retype: either way the target is resolved here, so RefuseTypeChange also covers primary constructors (which have no targetShape below).
        var target = parameters.Any(p => p.OriginalIndex is not null && (!string.IsNullOrWhiteSpace(p.Name) || !string.IsNullOrWhiteSpace(p.Type)))
            ? await _changeSignatureEngine.ResolveChangeSignatureTargetAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, containerName, signatureEntry, cancellationToken,
                specs.OfType<ExistingParameterSpec>().Select(spec => spec.OriginalIndex + 1).DefaultIfEmpty(0).Max())
            : null;
        ParameterRenameStageResult? renameStage = null;
        List<ParameterRename> renames = [];
        var renameOnly = false;
        if (target is not null)
        {
            if ((RefuseTypeChange(parameters, target.Parameters) ?? RefuseInvalidParameterName(parameters)) is { } argumentRefusal)
            {
                throw argumentRefusal;
            }

            renames = ReadParameterRenames(parameters, target.Parameters);
        }

        if (renames.Count > 0)
        {
            renameOnly = specs.Count == target!.Parameters.Count && specs.Select((spec, position) => spec is ExistingParameterSpec kept && kept.OriginalIndex == position).All(same => same);
            if (renameOnly && oldSignature == ChangeSignatureOldSignature.keepAsDeprecatedWrapper)
            {
                throw new TargetIneligibleException(ChangeSignatureToolMessages.WrapperOnRenameOnly(methodName))
                {
                    Facts = [SetInput("oldSignature", nameof(ChangeSignatureOldSignature.remove))]
                };
            }

            var removedIndexes = Enumerable.Range(0, target.Parameters.Count).Except(specs.OfType<ExistingParameterSpec>().Select(s => s.OriginalIndex)).ToHashSet();
            renameStage = await ChangeSignatureRenameStage.ApplyAsync(target, renames, removedIndexes, cancellationToken);
            if (renameStage.Error is not null)
            {
                throw new TargetIneligibleException(renameStage.Error);
            }
        }

        var renamed = renameStage?.Request;
        var result = renamed is not null && renameOnly
            ? new ChangeSignatureResult(new DocumentChangeSet(), [])
            : await _changeSignatureEngine.ChangeSignatureAsync(resolvedFilePath, methodName, specs, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken, oldSignature: oldSignature, containerName: containerName, signatureEntry: signatureEntry, renamedBase: renamed);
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
            // Read before ValidateAndApplyAsync writes: after an apply the committed declaration already has the new parameter list.
            targetShape = await _changeSignatureEngine.GetChangeSignatureTargetShapeAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry);
            // Nothing is written yet: the engine only computed the change set, so a refusal here leaves every file as it was (dry run and apply alike).
            if (targetShape is { } shape && (RefuseTypeChange(parameters, shape.Parameters) ?? RefuseIdentityList(parameters, shape.ParameterCount)) is { } unchangeableRefusal)
            {
                throw unchangeableRefusal;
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
            var noStageSummary = writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), reflectiveFindings, changes.Keys.ToList(), noStageSummaryNote, dryRun: false, diff: null, changedContent: changes, validated: false));
            return new ChangeSignatureView(noStageSummary) { ExtraFacts = [.. noStageSummary.ExtraFacts, .. MentionFacts(residualMentions)], Counterparts = counterparts, ResidualMentions = residualMentions };
        }

        var recordSignatureChanged = !dryRun && OperationContext.Current is not null
            ? await RecordSignatureChangedEffectAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, targetShape is { IsConstructor: true }, cancellationToken, containerName)
            : null;
        var apply = await ValidateAndApplyAsync(changes, $"Change signature of method '{methodName}'.", "ChangeSignature", dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: recordSignatureChanged);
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
        return new ChangeSignatureView(changeSignatureSummary with { OtherData = OtherDataItem.Merge(changeSignatureSummary.OtherData, wrapperFindings) }) { ExtraFacts = [.. changeSignatureSummary.ExtraFacts, .. MentionFacts(residualMentions)], Counterparts = counterparts, ResidualMentions = residualMentions };
    }

    private static IEnumerable<IEngineHint> MentionFacts(IReadOnlyList<RenamedParameterMentions>? mentions) => mentions?.SelectMany(m => m.Mentions.Facts) ?? [];

    private async Task<object> MoveAllTypesToFilesCore(DocumentChangeSet changes, bool autoStage, bool dryRun, bool returnDiff, string description, bool previewFiles, CancellationToken cancellationToken = default)
    {
        if (!autoStage)
        {
            return AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), null, changes.Keys.ToList(), description, dryRun: false, diff: null, changedContent: changes.Count == 0 ? null : changes, validated: false);
        }

        if (changes.Count == 0)
            return "No secondary types found to move.";
        var apply = await ValidateAndApplyAsync(changes, description, "MoveAllTypesToFiles", dryRun, returnDiff, cancellationToken: cancellationToken, createsFiles: true);
        if (previewFiles)
        {
            return new MoveAllTypesPreview
            {
                ChangeId = apply.ChangeId,
                DryRun = apply.DryRun,
                Diff = apply.Diff,
                Description = description,
                AffectedFiles = changes.Keys.Select(kvp => Path.GetFileName(kvp)!).ToList(),
                ContentPreviews = changes.ToDictionary(kvp => Path.GetFileName(kvp.Key)!, kvp => RefactoringToolHelpers.PreviewFileContent(kvp.Value)),
                Facts = apply.ChangeId is not null ? [new UndoChangeHint(apply.ChangeId)] : []
            };
        }

        return AppliedChangeSummary.From(apply, changes.Keys.ToList(), description, changedContent: changes, validated: true);
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: target is required for scope=file (a file path) and scope=project (a project name); ignored for scope=solution. Enforced at runtime, not by the schema.
    public async Task<object> MoveAllTypesToFilesTool(ToolCallReason reason, ScopeLevel scope, string? target = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                     // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        if (scope == ScopeLevel.file)
        {
            if (target is null)
            {
                throw new InvalidArgumentException("target (file path) is required for scope=file.");
            }

            // A relative target is anchored at the solution root; the engine's lookup compares absolute document paths.
            var targetFile = _workspaceManager.ResolveFromWire(target);
            DocumentLookup.RequireUnambiguous(await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken), targetFile);
            return await MoveAllTypesToFilesCore((await _refactoringEngine.MoveAllTypesToFilesAsync(targetFile, cancellationToken: cancellationToken)).Changes, autoStage, dryRun, returnDiff, $"Move all types to files in '{Path.GetFileName(targetFile.Absolute)}'", previewFiles: true, cancellationToken: cancellationToken);
        }

        if (scope == ScopeLevel.project)
        {
            if (target is null)
            {
                throw new InvalidArgumentException("target (project name) is required for scope=project.");
            }

            return await MoveAllTypesToFilesCore((await _refactoringEngine.MoveAllTypesToFilesInProjectAsync(target, cancellationToken: cancellationToken)).Changes, autoStage, dryRun, returnDiff, $"Move all types to files in project '{target}'", previewFiles: false, cancellationToken: cancellationToken);
        }

        if (scope == ScopeLevel.solution)
        {
            return await MoveAllTypesToFilesCore((await _refactoringEngine.MoveAllTypesToFilesInSolutionAsync(cancellationToken: cancellationToken)).Changes, autoStage, dryRun, returnDiff, "Move all types to files in solution", previewFiles: false, cancellationToken: cancellationToken);
        }

        throw new InvalidArgumentException($"Unknown scope '{scope}'. Valid: file, project, solution.");
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: either mappings, or filePath with exactly one of newNamespace and matchFolder=true (newNamespace names one namespace for every file; matchFolder derives it from the folder path). Enforced at runtime, not by the schema.
    public async Task<NamespaceChangeView> ChangeNamespaceTool(ToolCallReason reason, string? filePath, string? newNamespace = null, bool matchFolder = false, bool dryRun = false, Dictionary<string, string>? mappings = null, CancellationToken cancellationToken = default)
    {
        var useMappings = mappings is { Count: > 0 };
        List<(FilePathWrapper Path, string NewNamespace)>? plannedMappings = null;
        if (useMappings)
        {
            plannedMappings = ValidateNamespaceMappings(mappings!, filePath, newNamespace, matchFolder);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new InvalidArgumentException($"{nameof(filePath)} is empty. Options: pass a .cs file path, or a folder path to change every .cs file under it, or {nameof(mappings)} for several paths with one namespace each. Nothing was changed.");
            }

            var hasNamespace = !string.IsNullOrWhiteSpace(newNamespace);
            if (hasNamespace == matchFolder)
            {
                var given = hasNamespace ? $"both {nameof(newNamespace)} and {nameof(matchFolder)} were given" : $"neither {nameof(newNamespace)} nor {nameof(matchFolder)} was given";
                throw new InvalidArgumentException($"{char.ToUpperInvariant(given[0])}{given[1..]}, and exactly one names the target namespace. Options: pass {nameof(newNamespace)} for one namespace for every file, or {nameof(matchFolder)} true for the namespace each file's folder path gives. Nothing was changed.");
            }
        }

        var committed = default(Microsoft.CodeAnalysis.Solution);
        try
        {
            committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        }
        catch (SolutionNotLoadedException)
        {
            throw new SolutionNotLoadedException("No solution is loaded, so the files could not be resolved and nothing was changed.");
        }

        await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        var plan = plannedMappings is not null
            ? await ChangeNamespaceEngine.PlanAsync(plannedMappings, committed, cancellationToken)
            : await ChangeNamespaceEngine.PlanAsync(_workspaceManager.ResolveFromWire(filePath!), newNamespace, matchFolder, committed, cancellationToken);
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        var facts = plan.Notes.Select(fact => new OtherDataItem("ChangeNamespace", fact, FindingSeverity.Info)).ToList();
        if (plan.Files.Count == 0)
        {
            return new NamespaceChangeView(AppliedChangeSummary.From(lineChanges: null, findings: facts, affectedFiles: [], description: "No file changed: every file already declares the target namespace, and no other file referenced its types.", dryRun: dryRun, returnDiffDeclared: false));
        }

        var proposed = new DocumentChangeSet();
        foreach (var file in plan.Files)
        {
            proposed[file.FilePath] = file.NewText;
        }

        // The rewrite splices into each workspace document's text, which carries no BOM: put back the BOM of each file on disk, because the write below is verbatim.
        var affectedFiles = plan.Files.Select(file => file.FilePath).ToList();
        var changes = await MoveFileCopyAndObsolete.WithDiskBomsAsync(proposed, affectedFiles, cancellationToken);
        ApplyOutcome apply;
        try
        {
            apply = await _validateAndApply.ValidateAndApplyAsync(
                _validationEngine, _workspaceManager, _logger, changes, "change_namespace",
                dryRun: dryRun,
                cancellationToken: cancellationToken,
                describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList()),
                describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes),
                verbatim: true);
        }
        catch (Exception ex) when (ex is IWriteFailure { ErrorCode: FailureCode.ValidationFailed })
        {
            throw ((IWriteFailure)ex).With($"Changing the namespace of {(plannedMappings is not null ? $"the {plannedMappings.Count} mapped path(s)" : $"'{filePath}'")} would break the build; nothing was written. ");
        }

        var target = plannedMappings is not null ? $"the namespaces of the {plannedMappings.Count} mapped path(s)" : matchFolder ? "the namespace the folder path gives" : $"'{newNamespace!.Trim()}'";
        var description = DescribeNamespaceChange(plan, target, apply.DryRun, solutionRoot);
        var namespaceSummary = AppliedChangeSummary.From(apply, affectedFiles, description, returnDiffDeclared: false);
        var reported = namespaceSummary with { OtherData = OtherDataItem.Merge(namespaceSummary.OtherData, facts) };
        return await NamespaceChangeView.CreateAsync(reported, ChangeNamespaceEngine.WithRewrites(committed, plan.Files), plan.StaleNames, solutionRoot, cancellationToken);
    }

    // Validates the mappings form and resolves its paths. Every refusal names the cause and the parameter change that fixes it, in prose.
    private List<(FilePathWrapper Path, string NewNamespace)> ValidateNamespaceMappings(Dictionary<string, string> mappings, string? filePath, string? newNamespace, bool matchFolder)
    {
        var bad = mappings.Where(pair => string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)).ToList();
        if (bad.Count > 0)
        {
            var named = bad.Select(pair => string.IsNullOrWhiteSpace(pair.Key) ? $"an entry with no path (namespace '{pair.Value}')" : $"'{pair.Key}' has no namespace");
            throw new InvalidArgumentException($"Every {nameof(mappings)} entry needs a path and a namespace, but {string.Join(", ", named)}. Give each such entry a path and a namespace, or drop it from {nameof(mappings)}. Nothing was changed.");
        }

        var alongside = new List<string>();
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            alongside.Add(nameof(filePath));
        }

        if (!string.IsNullOrWhiteSpace(newNamespace))
        {
            alongside.Add(nameof(newNamespace));
        }

        if (matchFolder)
        {
            alongside.Add(nameof(matchFolder));
        }

        if (alongside.Count > 0)
        {
            throw new InvalidArgumentException($"{nameof(mappings)} was given together with {string.Join(" and ", alongside)}, and {nameof(mappings)} carries its own paths and namespaces. Pass only {nameof(mappings)}: leave {string.Join(" and ", alongside)} out. Nothing was changed.");
        }

        var resolved = mappings.Select(pair => (Entry: pair, Path: _workspaceManager.ResolveFromWire(pair.Key.Trim()))).ToList();
        var same = resolved.GroupBy(item => item.Path.Absolute, PathComparison.Comparer).FirstInOrderOrDefault(group => group.Count() > 1);
        if (same is not null)
        {
            throw new InvalidArgumentException($"{string.Join(" and ", same.Select(item => $"'{item.Entry.Key}'"))} name the same path, and one path gets one namespace. Keep one of those {nameof(mappings)} entries and drop the others. Nothing was changed.");
        }

        return resolved.Select(item => (item.Path, item.Entry.Value.Trim())).ToList();
    }

    // Facts only: how many files and references the change touched, and the old-namespace using directives the move left unresolved with how each was handled.
    private static string DescribeNamespaceChange(CallerRewriteResult plan, string target, bool dryRun, string? solutionRoot)
    {
        const int maxListed = 20;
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
        // One bare name given for both resolves to one file, whose finding is reported once.
        return target is null || target.Finding?.Message == source.Finding?.Message ? withSource : target.WithFinding(withSource);
    }

    public async Task<AppliedChangeSummary> MoveMemberTool(ToolCallReason reason, string sourceFilePath, string sourceClassName, string[] memberNames, string targetClassName, string? targetFilePath = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                              // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
    bool dryRun = false, bool returnDiff = false, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, Dictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null, bool createStaticTarget = false, UnresolvedSitesMode unresolvedSites = UnresolvedSitesMode.refuse, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        if (unresolvedSites != UnresolvedSitesMode.refuse)
        {
            return await MoveMemberWithForwardingAsync(reason, sourceFilePath, sourceClassName, memberNames, targetClassName, targetFilePath, dryRun, returnDiff, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver, createStaticTarget, unresolvedSites, cancellationToken);
        }

        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        var sourceWriteTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, sourceFilePath, cancellationToken);
        FilePathWrapper resolvedSourceFilePath = sourceWriteTarget.Path;
        if (memberNames == null || memberNames.Length == 0)
        {
            throw new InvalidArgumentException("memberNames is required and must be non-empty.");
        }

        // A move that removes the member rewrites the callers it finds. A move between parts of one partial type rewrites none.
        // TODO: equal simple names are taken for parts of one type; same-named types in two namespaces are not refused.
        if (oldMember == MoveMemberOldMember.remove && !string.Equals(sourceClassName, targetClassName, StringComparison.Ordinal))
        {
            await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        }
        

        // A target that does not exist yet (a new class file) resolves to the requested path unchanged.
        var targetWriteTarget = string.IsNullOrEmpty(targetFilePath) ? null : await WriteTargetResolver.ResolveAsync(_workspaceManager, targetFilePath, cancellationToken);
        FilePathWrapper? resolvedTargetFilePath = targetWriteTarget?.Path;
        var result = await _memberMoveEngine.MoveMemberAsync(resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver, createStaticTarget);
        if (!autoStage)
        {
            return WithMoveFindings(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, result.Changes, cancellationToken), null, result.Changes.Keys.ToList(), $"Move [{string.Join(", ", memberNames)}] from '{sourceClassName}' to '{targetClassName}'.", dryRun: false, diff: null, changedContent: result.Changes.Count == 0 ? null : result.Changes, validated: false), sourceWriteTarget, targetWriteTarget);
        }

        // In MultiAgent mode another agent could edit the unresolved files between the steps of a multi-step
        // edit, so refuse before anything is written. dryRun is unchanged.
        if (!dryRun && AgentOperatingModeOptions.Effective == AgentOperatingMode.MultiAgent && result.PendingLedgerEntries is { Count: > 0 } multiAgentPending)
        {
            var (multiAgentRetries, multiAgentNote) = await UnresolvedCallSiteRetriesAsync(multiAgentPending.Select(e => (e.FilePath, e.Line)).ToList(), resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, callSiteFixups, fieldMap, forwarderReceiver, createStaticTarget, cancellationToken);
            throw WriteRefusal.ToException(UnresolvedCallSitesError(multiAgentPending, "MultiAgent mode: a move that leaves call sites unresolved would leave a scoped ledger of unresolved call sites that another agent could edit around, so nothing was written. ", multiAgentRetries, multiAgentNote));
        }

        // Moved effects (see EditEffect) only for a real apply that removes the source member: a keep mode leaves a forwarder under the old name, so "moved" would be false for a later lookup.
        var recordMoved = !dryRun && oldMember == MoveMemberOldMember.remove && OperationContext.Current is not null
            ? await RecordMovedEffectAsync(resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, result.Changes, cancellationToken)
            : null;
        ApplyOutcome apply;
        try
        {
            apply = await ValidateAndApplyAsync(result.Changes, $"Move [{string.Join(", ", memberNames)}] from '{sourceClassName}' to '{targetClassName}'.", "MoveMember", dryRun, returnDiff, cancellationToken: cancellationToken, expectedEdits: result.AppliedEdits, recordEffects: recordMoved, createsFiles: true);
        }
        // A PartialWriteException is not caught: nothing below may replace a text that says files were changed.
        catch (WriteRejectedException ex)
        {
            var error = ToolErrorDetail.ToResultError(ex, "MoveMember");
            // A collateral-change, EOL-change or failed-write-check refusal is the real cause on its own (a step after
            // the engine's edits rewrote text they did not touch, the write would flip line endings, or a check threw), so return it as-is rather than
            // let the unresolved-call-site hints below mask it.
            if (IsRefusalThatMustNotBeMasked(error.ErrorCode))
            {
                throw;
            }

            // The compile-gate rejection is often just a symptom: the engine already knows
            // exactly which call sites it couldn't rewrite and why (BlockReason,
            // CandidatesInScope) - surface that instead of the raw compiler-error dump so the
            // caller can retry with a correct callSiteFixups entry rather than guessing.
            if (result.PendingLedgerEntries is { Count: > 0 } unresolvedEntries)
            {
                var (ledgerRetries, ledgerNote) = await UnresolvedCallSiteRetriesAsync(unresolvedEntries.Select(e => (e.FilePath, e.Line)).ToList(), resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, callSiteFixups, fieldMap, forwarderReceiver, createStaticTarget, cancellationToken);
                throw WriteRefusal.ToException(UnresolvedCallSitesError(unresolvedEntries, string.Empty, ledgerRetries, ledgerNote) with { OtherData = error.OtherData });
            }

            if (result.SkippedCallSites.Count > 0)
            {
                var groups = UnresolvedCallSiteGroups.FromSkipped(result.SkippedCallSites, UnresolvedCallSitesStatement);
                var summary = $"{result.SkippedCallSites.Count} call site(s) in {groups.Count} file(s)";
                var (skippedRetries, skippedNote) = await UnresolvedCallSiteRetriesAsync(result.SkippedCallSites.Select(s => (s.FilePath.Absolute, s.LineNumber)).ToList(), resolvedSourceFilePath, sourceClassName, memberNames, targetClassName, resolvedTargetFilePath, callSiteFixups, fieldMap, forwarderReceiver, createStaticTarget, cancellationToken);
                throw WriteRefusal.ToException(new ResultError(FailureCode.UnresolvedCallSites, $"{summary} could not be automatically rewritten, so the move was rejected. " + UnresolvedCallSitesStatement + skippedNote, $"{summary}; see structuredDetail", groups.Cast<object>().ToList()) { OtherData = error.OtherData, Facts = skippedRetries });
            }

            // Raw compile-gate rejection. If caller-supplied fixups were applied and the errors sit
            // on the very lines those fixups rewrote, say so up front - otherwise the dump reads as
            // a compiler problem, not as "your fixup value is wrong".
            if (callSiteFixups is { Count: > 0 })
            {
                var attributed = AttributeValidationErrorsToCallSiteFixups(error, ex.Failure.Diagnostics, result.AppliedFixups, _workspaceManager.GetSolutionRoot());
                if (!ReferenceEquals(attributed, error))
                {
                    throw WriteRefusal.ToException(attributed);
                }
            }

            throw;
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
        IReadOnlyList<IEngineHint> ledgerFacts = [];
        if (!dryRun && result.PendingLedgerEntries is { Count: > 0 } pendingEntries)
        {
            var opened = _workspaceManager.OperationLedger.TryOpen(result.PendingLedgerOperationName ?? "MoveMember", pendingEntries, out var rejectionReason, apply.ChangeId);
            summaryNote += opened ? $" Opened a scoped operation ledger with {pendingEntries.Count} unresolved call site(s). While the ledger is open, writes to files with no unresolved entry are refused." : $" WARNING: {pendingEntries.Count} call site(s) could not be automatically rewritten, and a ledger could not be opened to track them ({rejectionReason}). Fix them manually: " + string.Join("; ", pendingEntries.Select(e => $"{Path.GetFileName(e.FilePath)}:{e.Line} ({e.BlockReason})"));
            if (!opened)
            {
                ledgerFacts = [new LedgerHint(LedgerHintKey.List)];
            }
        }

        if (result.SkippedCallSites.Count > 0)
            summaryNote += $" {result.SkippedCallSites.Count} call site(s) could not be automatically rewritten and must be fixed manually: " + string.Join("; ", result.SkippedCallSites.Select(s => $"{Path.GetFileName(s.FilePath)}:{s.LineNumber} ({s.Reason})"));
        // Not wired into MemberChangedContentResult: this can touch 2-3 files (source, target,
        // and any rewritten call-site files) with no single "the new text" the way Member's
        // single-file operations do. The moved text is NOT echoed on a real apply or a dry run:
        // returnDiff defaults to false and AppliedChangeSummary drops ChangedContent unless
        // InlineOnApply is on. Fetch it via the largeResult handle (apply), or pass returnDiff: true.
        var moveSummary = WithMoveFindings(AppliedChangeSummary.From(apply, result.Changes.Keys.ToList(), summaryNote, changedContent: result.Changes, validated: true, editSpans: apply.DryRun ? AppliedEditSpan.FromEdits(result.AppliedEdits) : null), sourceWriteTarget, targetWriteTarget);
        return moveSummary with { OtherData = OtherDataItem.Merge(moveSummary.OtherData, conversionFindings), ExtraFacts = [.. moveSummary.ExtraFacts, .. ledgerFacts] };
    }

    /// <summary>
    /// The unresolvedSites forwarding modes: phase 1 is a keep-mode MoveMember (applied, compile-gated), phase 2 retargets the callers of the
    /// kept forwarders and removes the forwarders left unreferenced (applied, compile-gated). A phase 2 refusal is reported, never thrown:
    /// the move stays applied and the forwarders keep the callers compiling.
    /// </summary>
    private async Task<AppliedChangeSummary> MoveMemberWithForwardingAsync(ToolCallReason reason, string sourceFilePath, string sourceClassName, string[] memberNames, string targetClassName, string? targetFilePath, bool dryRun, bool returnDiff, bool autoResolveCallSites, Dictionary<string, string>? callSiteFixups, Dictionary<string, string>? fieldMap, MoveMemberOldMember oldMember, string? forwarderReceiver, bool createStaticTarget, UnresolvedSitesMode unresolvedSites, CancellationToken cancellationToken)
    {
        if (oldMember != MoveMemberOldMember.remove)
        {
            // With autoResolveCallSites false the oldMember retry sets it too, or the next check would refuse the retry.
            var removeSet = new Dictionary<string, string> { ["oldMember"] = nameof(MoveMemberOldMember.remove) };
            if (!autoResolveCallSites)
            {
                removeSet["autoResolveCallSites"] = "true";
            }

            throw new InvalidArgumentException($"unresolvedSites '{unresolvedSites}' runs the move with a kept forwarder itself, so oldMember '{oldMember}' does not combine with it.")
            {
                Facts = [new RetryInputsHint(removeSet, []), SetInput("unresolvedSites", nameof(UnresolvedSitesMode.refuse))]
            };
        }

        if (!autoResolveCallSites)
        {
            // A plain move with oldMember remove refuses a forwarderReceiver, so the refuse retry drops it.
            throw new InvalidArgumentException($"unresolvedSites '{unresolvedSites}' resolves call sites itself, so autoResolveCallSites: false does not combine with it.")
            {
                Facts = [SetInput("autoResolveCallSites", "true"), new RetryInputsHint(new Dictionary<string, string> { ["unresolvedSites"] = nameof(UnresolvedSitesMode.refuse) }, ["forwarderReceiver"])]
            };
        }

        // Phase 2 rewrites the callers found, so the refusal comes before phase 1 writes anything.
        await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        

        // TODO: dryRun of a forwarding mode shows phase 1 only; which call sites stay on forwarders is unknown until the move applies.
        // TODO: LineChanges, EditSpans and Diff of a forwarding mode cover phase 1 only; the phase 2 edits are listed through AffectedFiles.
        AppliedChangeSummary moveSummary;
        try
        {
            moveSummary = await MoveMemberTool(reason, sourceFilePath, sourceClassName, memberNames, targetClassName, targetFilePath, dryRun, returnDiff, autoResolveCallSites, callSiteFixups: null, fieldMap: fieldMap, oldMember: MoveMemberOldMember.keepAsDeprecatedWrapper, forwarderReceiver: forwarderReceiver, createStaticTarget: createStaticTarget, unresolvedSites: UnresolvedSitesMode.refuse, cancellationToken: cancellationToken);
        }
        catch (TargetIneligibleException ex)
        {
            // An engine retry that already drops unresolvedSites is the plain move; do not offer it twice.
            IReadOnlyList<IEngineHint> facts = ex.Facts.OfType<RetryInputsHint>().Any(retry => retry.Remove.Contains("unresolvedSites"))
                ? ex.Facts
                : [.. ex.Facts, new RetryInputsHint(new Dictionary<string, string> { ["unresolvedSites"] = nameof(UnresolvedSitesMode.refuse) }, ["forwarderReceiver"])];
            throw new TargetIneligibleException($"unresolvedSites '{unresolvedSites}' needs members that can keep a forwarder: {ex.Message}", ex) { Facts = facts };
        }

        if (dryRun)
        {
            return moveSummary with { OtherData = OtherDataItem.Merge(moveSummary.OtherData, [new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, "retarget phase not previewed (it runs after the move applies)", FindingSeverity.Info)]) };
        }

        // Phase 1 records no Moved effect (the forwarder keeps the old name); phase 2 records one per forwarder it removes.
        IReadOnlyList<ForwarderMethod> removedMethods = [];
        Action RecordRemovedForwardersAsMoved(ForwarderRetargetResult result)
        {
            removedMethods = result.RemovedForwarders;
            var moved = removedMethods.Select(f => ((ISymbol)f.Symbol, f.TargetType.DeclaringSyntaxReferences.FirstInOrderOrDefault()?.SyntaxTree.FilePath)).ToList();
            return EditEffectEmitters.Moved(_workspaceManager, moved, targetClassName);
        }

        RetargetForwarderCallersResult retarget;
        try
        {
            retarget = await RetargetForwarderCallersTool(reason, sourceFilePath, sourceClassName, memberNames, callSiteFixups, introduceInitializers: null, removeForwarders: true, dryRun: false, returnDiff: returnDiff, deriveInitializers: unresolvedSites == UnresolvedSitesMode.introduceThenForward, offerDeriveRetry: false, effectsOf: RecordRemovedForwardersAsMoved, cancellationToken: cancellationToken);
        }
        // A partial retarget left files changed, so it must not be reported as a refused phase with the forwarders intact.
        catch (PartialWriteException partial)
        {
            if (moveSummary.ChangeId is not { } partialMoveChangeId)
            {
                throw;
            }

            // No undo is offered: a partial write records no blob, and the files left changed depend on the moved member.
            var partialMoveNote = new OtherDataItem("MoveMember", $"The move itself is change {partialMoveChangeId}.", FindingSeverity.Warning);
            throw partial.With(messagePrefix: $"The phase 1 move (change {partialMoveChangeId}) stays applied. Undoing it is not offered, because the files the retarget left changed depend on the moved member; finish or revert those files by hand. ", addOtherData: [partialMoveNote]);
        }
        catch (SentinelException refusal)
        {
            // OtherDataItem holds one fact: the refusal's first re-read target goes with the warning. A retry of the refusal's own
            // inputs would repeat the MoveMember call, not the retarget, so it is not passed on.
            var refusalMessage = refusal.Message.Length > 600 ? refusal.Message[..600] + "..." : refusal.Message;
            var applied = moveSummary.ChangeId is null ? string.Empty : $" (change {moveSummary.ChangeId})";
            // A missing, ambiguous or ineligible target refuses the same retarget again, so no later run is offered for those.
            var canRunLater = refusal is not (TargetIneligibleException or NotFoundException or AmbiguousTargetException);
            var next = canRunLater
                ? "Once the cause is fixed the retarget can be run later as a separate step (on a lean toolset it is switched on on demand)."
                : "Running the retarget again on its own would be refused for the same reason.";
            var warnings = new List<OtherDataItem>
            {
                new(OtherDataItem.Sources.MoveMemberRetarget, $"Retarget phase refused ({refusal.ErrorCode}): {refusalMessage} The move stays applied{applied} and the forwarders remain [Obsolete], so callers still compile. {next}", FindingSeverity.Warning) { Fact = refusal.Facts.Where(fact => fact is not RetryInputsHint).FirstInOrderOrDefault() }
            };
            IReadOnlyList<IEngineHint> retargetFacts = [];
            if (canRunLater)
            {
                var source = await WriteTargetResolver.ResolveAsync(_workspaceManager, sourceFilePath, cancellationToken);
                retargetFacts = [new ForwarderRetargetHint(source.Path.Absolute, sourceClassName)];
            }

            return moveSummary with { OtherData = OtherDataItem.Merge(moveSummary.OtherData, warnings), ExtraFacts = [.. moveSummary.ExtraFacts, .. retargetFacts] };
        }

        var removedForwarders = retarget.Forwarders.Where(f => f.Kind == ForwarderDispositionKind.Removed).ToList();
        var items = new List<OtherDataItem>();
        var undoOrder = retarget.Applied.ChangeId is { } second && moveSummary.ChangeId is { } first ? $" Undo change {second} first, then change {first}." : string.Empty;
        items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, $"Retargeted {retarget.Retargeted.Count} call site(s), introduced {retarget.IntroducedFields.Count} receiver field(s), removed {removedForwarders.Count} forwarder(s).{undoOrder}", FindingSeverity.Info));
        foreach (var group in UnresolvedCallSiteGroups.FromRetarget(retarget.Unresolved, "The site keeps calling the [Obsolete] forwarder until it is edited."))
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, "Left on the [Obsolete] forwarder: " + UnresolvedCallSiteGroups.FormatLine(group), FindingSeverity.Info));
        }

        if (retarget.RefusedMembers.Count > 0)
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, "Members not treated as forwarders: " + string.Join("; ", retarget.RefusedMembers), FindingSeverity.Info));
        }

        var removedFieldNames = retarget.RemovedReceiverFields.Select(f => f.FieldName).ToHashSet(StringComparer.Ordinal);
        if (removedFieldNames.Count > 0)
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, $"Removed the receiver field(s) {string.Join(", ", removedFieldNames.Select(n => $"'{n}'"))} from '{sourceClassName}', with any constructor assignments of them: nothing else used them after the forwarders went.", FindingSeverity.Info));
        }

        var unusedParameters = retarget.RemovedReceiverFields.SelectMany(f => f.UnusedConstructorParameters ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (unusedParameters.Count > 0)
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, $"Constructor parameter(s) now unused (kept, their callers still pass them): {string.Join("; ", unusedParameters)}.", FindingSeverity.Info));
        }

        var keptFields = removedMethods
            .Where(f => f.ReceiverFieldName is { } name && !removedFieldNames.Contains(name))
            .Select(f => $"'{f.ReceiverFieldName}' of type '{f.TargetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (keptFields.Count > 0)
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, $"The old class '{sourceClassName}' keeps its receiver field(s) {string.Join(", ", keptFields)}: still used, not private, or assigned something other than a constructor parameter or 'new' in a constructor, so not removed.", FindingSeverity.Info));
        }

        if (retarget.IntroducedFields.Count > 0)
        {
            items.Add(new OtherDataItem(OtherDataItem.Sources.MoveMemberRetarget, "Derived initializers keep each holder's creation shape with the type swapped. A generic-helper shape (Create<New>(..), GetRequiredService<New>(..)) resolves the new type at runtime and compiles for any type argument, so the new type needs to be registered or constructible there.", FindingSeverity.Info));
        }

        var affectedFiles = moveSummary.AffectedFiles.Concat(retarget.Applied.AffectedFiles).Distinct().ToList();
        // The retarget is the second change, so its undo is listed before the move's own (the summary derives that one).
        IReadOnlyList<IEngineHint> secondUndo = retarget.Applied.ChangeId is { } secondChangeId ? [new UndoChangeHint(secondChangeId)] : [];
        return moveSummary with
        {
            AffectedFiles = affectedFiles,
            OtherData = OtherDataItem.Merge(moveSummary.OtherData, items),
            ExtraFacts = [.. moveSummary.ExtraFacts, .. secondUndo],
            UnusedConstructorParameters = unusedParameters.Count > 0 ? unusedParameters : null,
        };
    }

    // One name for the McpServerTool attribute, the apply operation name and the ToResultError context. ErrorPolicyIntentTable keys it by literal (Common cannot see this constant).
    private const string ExtractClassWithForwardersToolName = "ExtractClassWithForwarders";

    // Public and declared once so the tools class references it (a deviation from the two private tool-name constants above).
    public const string RetargetForwarderCallersToolName = "RetargetForwarderCallers";

    public async Task<ExtractClassWithForwardersResult> ExtractClassWithForwardersTool(ToolCallReason reason, string filePath, string className, string[] methodNames, string targetClassName, ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll, string? stripAttributes = null, bool dryRun = false, bool returnDiff = false, CancellationToken cancellationToken = default)
    {
        // No autoStage parameter: stage-then-apply is retired, so the change is always validated and applied (dryRun aside).
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        if (methodNames == null || methodNames.Length == 0)
        {
            throw new InvalidArgumentException("methodNames is required and must be non-empty.");
        }

        var extraction = await _extractionEngine.ExtractAsync(resolvedFilePath, className, methodNames, targetClassName, errorPolicy, cancellationToken, stripAttributes);
        var changes = extraction.Changes;
        var note = $"Extracted [{string.Join(", ", methodNames)}] from '{className}' into '{targetClassName}', leaving forwarders in '{className}'.";
        var apply = await ValidateAndApplyAsync(changes, note, ExtractClassWithForwardersToolName, dryRun, returnDiff, cancellationToken: cancellationToken, createsFiles: true);

        return new ExtractClassWithForwardersResult
        {
            Applied = AppliedChangeSummary.From(apply, changes.Keys.ToList(), note, changedContent: changes, validated: true, editSpans: null),
            Warnings = extraction.Warnings
        };
    }

    public async Task<RetargetForwarderCallersResult> RetargetForwarderCallersTool(ToolCallReason reason, string filePath, string className, string[]? memberNames = null, Dictionary<string, string>? callSiteFixups = null, Dictionary<string, string>? introduceInitializers = null, bool removeForwarders = false, bool dryRun = false, bool returnDiff = false, bool deriveInitializers = false, bool offerDeriveRetry = true, Dictionary<string, string>? propertyAccessors = null, Func<ForwarderRetargetResult, Action>? effectsOf = null, CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        // Partial application is the default: unresolved sites are listed in Unresolved, never returned as an error.
        var result = await _forwarderRetargetEngine.RetargetAsync(resolvedFilePath, className, memberNames, callSiteFixups, introduceInitializers, removeForwarders, deriveInitializers: deriveInitializers, propertyAccessors: propertyAccessors, cancellationToken: cancellationToken);
        var changes = result.Changes;
        var note = $"Retargeted {result.Retargeted.Count} call site(s) of forwarders in '{className}'; {result.Unresolved.Count} unresolved.";
        var apply = await ValidateAndApplyAsync(changes, note, RetargetForwarderCallersToolName, dryRun, returnDiff, cancellationToken: cancellationToken, recordEffects: effectsOf?.Invoke(result));

        IReadOnlyList<IEngineHint> facts = offerDeriveRetry && !deriveInitializers && introduceInitializers is not { Count: > 0 }
            ? await DeriveRetryFactsAsync(result, resolvedFilePath, className, memberNames, callSiteFixups, removeForwarders, dryRun, propertyAccessors, cancellationToken)
            : [];
        return new RetargetForwarderCallersResult
        {
            Facts = facts,
            Applied = AppliedChangeSummary.From(apply, changes.Keys.ToList(), note, changedContent: changes, validated: true, editSpans: null),
            Retargeted = result.Retargeted,
            Unresolved = result.Unresolved,
            Forwarders = result.Forwarders,
            IntroducedFields = result.IntroducedFields,
            RemovedHolderFields = result.RemovedHolderFields,
            RemovedReceiverFields = result.RemovedReceiverFields,
            RefusedMembers = result.RefusedMembers
        };
    }

    /// <summary>
    /// The deriveInitializers retry of a retarget that ran without any initializer option. Offered only when a trial of exactly the
    /// retried call (nothing is written) resolves a further site and compiles; it runs against the solution as this call left it.
    /// </summary>
    private async Task<IReadOnlyList<IEngineHint>> DeriveRetryFactsAsync(ForwarderRetargetResult result, FilePathWrapper filePath, string className, string[]? memberNames, Dictionary<string, string>? callSiteFixups, bool removeForwarders, bool dryRun, Dictionary<string, string>? propertyAccessors, CancellationToken cancellationToken)
    {
        // Introduction only serves a site with no receiver candidate, so no other refusal reason is worth a trial.
        if (!result.Unresolved.Any(site => site.Reason == RetargetRefusalReason.NoCandidateIntroducible))
        {
            return [];
        }

        // After a real apply the fixups are used up and their line keys may have shifted, so the retry drops them.
        var retryFixups = dryRun ? callSiteFixups : null;
        try
        {
            var trial = await _forwarderRetargetEngine.RetargetAsync(filePath, className, memberNames, retryFixups, introduceInitializers: null, removeForwarders, deriveInitializers: true, propertyAccessors: propertyAccessors, cancellationToken: cancellationToken);
            var alreadyResolved = dryRun ? result.Retargeted.Count : 0;
            if (trial.Retargeted.Count <= alreadyResolved || (await _validationEngine.ValidateChangesAsync(trial.Changes, null, cancellationToken)).IsError)
            {
                return [];
            }
        }
        catch (SentinelException)
        {
            // The retried call would be refused, so it is not offered; this call's own outcome stands.
            return [];
        }

        IReadOnlyList<string> remove = !dryRun && callSiteFixups is not null ? ["callSiteFixups"] : [];
        return [new RetryInputsHint(new Dictionary<string, string> { ["deriveInitializers"] = "true" }, remove)];
    }

    /// <summary>
    /// Names each parameter combination DeleteUnusedSymbol cannot use when no resolution strategy was complete, so
    /// the agent can fix the call in one retry. Returns null when none applies (the caller keeps the generic message).
    /// </summary>
    private async Task<string?> DescribeMissingParameterAsync(FilePathWrapper filePathResolved, string projectName, string docCommentId, int line, int column, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (!string.IsNullOrEmpty(docCommentId) && string.IsNullOrEmpty(projectName))
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var declaringProjects = solution is null
                ? new List<string>()
                : solution.GetDocumentIdsWithFilePath(filePathResolved)
                    .Select(id => solution.GetProject(id.ProjectId)?.Name)
                    .OfType<string>().Distinct().ToList();
            var sentence = "projectName is required with docCommentId.";
            if (declaringProjects.Count == 1)
                sentence += $" The file declares in project '{declaringProjects[0]}'; retry with projectName: \"{declaringProjects[0]}\" and the same docCommentId.";
            else if (declaringProjects.Count > 1)
                sentence += $" The file declares in projects {string.Join(", ", declaringProjects.Select(p => $"'{p}'"))}; retry with projectName set to one of them and the same docCommentId.";
            problems.Add(sentence);
        }

        if (!string.IsNullOrEmpty(projectName) && string.IsNullOrEmpty(docCommentId))
            problems.Add("docCommentId is required with projectName (a project name alone does not identify a symbol). A symbol search returns the docCommentId; symbolName, or line and column, also identify the symbol.");

        if (line > 0 && column <= 0)
            problems.Add($"column is required with line (got line {line}, column {column}). Pass the 1-based column of the declaration, or use symbolName instead.");

        if (column > 0 && line <= 0)
            problems.Add($"line is required with column (got column {column}, line {line}). Pass the 1-based line of the declaration, or use symbolName instead.");

        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    public async Task<object> DeleteUnusedSymbol(ToolCallReason reason, string filePath,
        string projectName = "", string docCommentId = "", string? symbolName = null,
        string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null,
        int line = 0, int column = 0, CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
        async Task<object> ApplyAndRespondAsync(DocumentEditResult result, string? resolutionNote = null)
        {
            var changes = new DocumentChangeSet
            {
                [filePathResolved] = result.UpdatedText
            };
            ApplyChangesResult apply;
            try
            {
                apply = await _workspaceManager.ApplyProposedChangesAsync(changes, retryCount: 3, validateChanges: true, cancellationToken: cancellationToken, operationLabel: "DeleteUnusedSymbol", staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
            }
            catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
            {
                throw new EditRefusedException(FailureCode.ValidationFailed, $"DeleteUnusedSymbol introduces new compiler errors - change not applied. Fix diagnostics and retry: {ex.Failure.Diagnostics.Diagnostics.ToJson()}");
            }

            var changeId = Guid.NewGuid().ToString("n")[..8];
            await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "safe_delete_unused_symbol", apply, changeId);
            // ApplyChangesResult has no ApplyOutcome, so From cannot take the change id: set it with 'with'.
            var deleteSummary = AppliedChangeSummary.From(new List<FileLineChange> { FileLineChange.Compute(filePathResolved, apply.PreImages != null && apply.PreImages.TryGetValue(filePathResolved, out var before) ? before : null, result.UpdatedText) }, apply.OtherData, [filePathResolved], $"Deleted unused symbol in {Path.GetFileName(filePathResolved)}.", dryRun: false) with { ChangeId = changeId };
            deleteSummary = writeTarget.WithFinding(deleteSummary);
            var deleteNotes = new[] { resolutionNote }.Concat(result.Warnings ?? []).Where(note => !string.IsNullOrEmpty(note));
            return deleteSummary with { OtherData = OtherDataItem.Merge(deleteSummary.OtherData, deleteNotes.Select(note => new OtherDataItem(OtherDataItem.Sources.DeleteUnusedSymbol, note!, FindingSeverity.Caution)).ToList()) };
        }

        if (!string.IsNullOrEmpty(docCommentId) && !string.IsNullOrEmpty(projectName))
        {
            // A miss throws NotFoundException with facts; the boundary reports the retry as a hint.
            SymbolResolution resolution = await _workspaceManager.Symbols.ResolveFromWireAsync(projectName, docCommentId, cancellationToken);
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, resolution.Symbol!, cancellationToken);
            return await ApplyAndRespondAsync(result, resolution.Note);
        }

        if (!string.IsNullOrEmpty(symbolName))
        {
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, symbolName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            return await ApplyAndRespondAsync(result);
        }

        if (line > 0 && column > 0)
        {
            var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, line, column, cancellationToken);
            return await ApplyAndRespondAsync(result);
        }

        throw new InvalidArgumentException(await DescribeMissingParameterAsync(filePathResolved, projectName, docCommentId, line, column, cancellationToken) ?? "DeleteUnusedSymbol requires one of: (projectName, docCommentId) for handle-based resolution, (symbolName, optionally with contextSnippet/lineBefore/lineAfter) for name-based resolution, or (line, column) for legacy line/column-based resolution.");
    }
}
