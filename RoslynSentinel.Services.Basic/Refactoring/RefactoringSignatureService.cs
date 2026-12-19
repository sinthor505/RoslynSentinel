using Microsoft.Extensions.Logging;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Refactoring;

// Decision 7 step 3 (plan_split_workspace_refactoring_tools_for_di.md): implementation half of the
// RefactoringSignatureTools/Service pair. Method bodies below are moved verbatim from
// RefactoringStructuralTools.cs (RenameSymbolTool, MethodSignatureTool, ChangeAccessibilityTool,
// ConstructorParameterTool) except for the ValidateAndApplyAsync private helper, which is duplicated
// per-Service-class (each new class owns its own thin instance wrapper around the shared static
// ValidateAndApplyHelper, per Decision 1-Amendment).
public class RefactoringSignatureService
{
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly SignatureEditEngine _signatureEditEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    // Which tools this server can serve, for the edit-impact next step; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public RefactoringSignatureService(
        BasicRefactoringEngine refactoringEngine,
        SignatureEditEngine signatureEditEngine,
        IWorkspaceManager workspaceManager,
        ValidationEngine validationEngine,
        SymbolNavigationEngine symbolNavigationEngine,
        ILogger logger,
        ValidateAndApplyService validateAndApply,
        ActiveToolSurface? activeToolSurface = null)
    {
        _activeToolSurface = activeToolSurface;
        _refactoringEngine = refactoringEngine;
        _signatureEditEngine = signatureEditEngine;
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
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
            describeValidationFailure: (report, ct) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, ct, editedFilePaths: changes.Keys.Select(k => (string)k).ToList(), isToolActive: _activeToolSurface is null ? null : _activeToolSurface.IsCallable),
            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface, removePaths, deletePaths),
            recordEffects: recordEffects);

    public async Task<object> RenameSymbol(
        ToolCallReason reason,
        string? projectName,
        string? docCommentId,
        string newName,
        bool dryRun = false,
        bool returnDiff = false,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default,
        string? filePath = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? symbolName = null,
        bool renameCounterparts = true)
    {
        // Exactly one selector: docCommentId (with projectName), or filePath + contextSnippet + symbolName.
        bool byDocCommentId = !string.IsNullOrEmpty(docCommentId);
        bool bySnippet = !string.IsNullOrEmpty(filePath) || !string.IsNullOrEmpty(contextSnippet) || !string.IsNullOrEmpty(symbolName)
            || !string.IsNullOrEmpty(lineBefore) || !string.IsNullOrEmpty(lineAfter);
        var selectorError = byDocCommentId && bySnippet ? RenameSymbolMessages.BothSelectors
            : !byDocCommentId && !bySnippet ? RenameSymbolMessages.NoSelector
            : byDocCommentId && string.IsNullOrEmpty(projectName) ? RenameSymbolMessages.DocCommentIdWithoutProjectName
            : bySnippet && (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(contextSnippet) || string.IsNullOrEmpty(symbolName))
                ? RenameSymbolMessages.IncompleteSnippetSelector
                : null;
        if (selectorError is not null)
        {
            throw new InvalidArgumentException(selectorError);
        }

        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        // Each not-found candidate is offered as this same call with only the id corrected (the request's own arguments). The delegate
        // runs at render time only, and names RenameSymbol only when it is callable (a null result keeps the neutral Search call).
        string? RetryRename(string candidateId)
        {
            if (_activeToolSurface is not null && !_activeToolSurface.IsCallable("RenameSymbol"))
            {
                return null;
            }

            var pairs = new List<(string Name, string Value)> { ("projectName", projectName!), ("docCommentId", candidateId), ("newName", newName) };
            if (dryRun)
            {
                pairs.Add(("dryRun", "true"));
            }

            if (returnDiff)
            {
                pairs.Add(("returnDiff", "true"));
            }

            return ToolCallHint.Call("RenameSymbol", pairs.ToArray());
        }

        Microsoft.CodeAnalysis.ISymbol symbol;
        SymbolHandle handle;
        string? docCommentIdNote = null;
        WriteTargetPath? writeTarget = null;
        if (byDocCommentId)
        {
            SymbolResolution resolution = await _workspaceManager.Symbols.ResolveFromWireAsync(
                projectName!, docCommentId!, cancellationToken, RetryRename);
            // The shared resolver also repairs a method id written without its parameter list (one method of that name is used and
            // the note says so; several overloads come back as an InvalidArgument error listing every full id).
            // TODO: migrate to Hints (typed hints slot)
            docCommentIdNote = resolution.Note;

            symbol = resolution.Symbol!;
            handle = resolution.Handle;
        }
        else
        {
            writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath!, cancellationToken);
            var (found, foundHandle, snippetError) = await ResolveRenameTargetBySnippetAsync(
                writeTarget.Path, filePath!, projectName, contextSnippet!, lineBefore, lineAfter, symbolName!, newName, renameCounterparts, dryRun, cancellationToken);
            if (snippetError is not null)
            {
                throw new ResultErrorException(snippetError);
            }

            symbol = found!;
            handle = foundHandle;
        }

        // A namespace rename replaces only the LAST segment of the namespace (IDE semantics); Roslyn's Renamer
        // rewrites the identifier token of every declaration, using directive and qualified name, so a dotted
        // newName would nest a second namespace under the parent instead of renaming. Refuse it up front.
        if (symbol is Microsoft.CodeAnalysis.INamespaceSymbol nsSymbol)
        {
            if (nsSymbol.IsGlobalNamespace)
            {
                throw new InvalidArgumentException("The global namespace cannot be renamed. Pass docCommentId 'N:<Namespace.Name>' of a named namespace.");
            }

            if (newName.Contains('.'))
            {
                throw new InvalidArgumentException($"newName '{newName}' contains '.'. A namespace rename replaces only the last segment: pass the new last segment only, e.g. 'Advanced' to turn A.B.Basic into A.B.Advanced. To move a namespace elsewhere, rename it segment by segment.");
            }

            if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(newName))
            {
                throw new InvalidArgumentException($"newName '{newName}' is not a valid C# identifier; pass the new last segment of the namespace.");
            }
        }

        RenameSymbolResult result = await _refactoringEngine.RenameSymbolAsync(
            handle, symbol, newName, cancellationToken, renameCounterparts);

        if (result.IsError)
        {
            throw new ResultErrorException(new ResultError(result.Code!, result.Error!));
        }

        // A rename to the current name is an idempotent no-op: succeed, write nothing, and say so. Keyed on the names, not the
        // change count: Roslyn's renamer can report the declaring document as changed although its text is identical.
        if (string.Equals(result.OldName, result.NewName, StringComparison.Ordinal))
        {
            var unchanged = new RenameSymbolView(
                null, dryRun, null, result.OldName, result.NewName, 0, result.UpdatedHandle, null, null, docCommentIdNote, null, null, null, null,
                [new OtherDataItem("RenameSymbol", $"The symbol is already named '{result.NewName}'; nothing was changed.", FindingSeverity.Info)]);
            return writeTarget is null ? unchanged : writeTarget.WithFinding(unchanged);
        }

        if (result.PendingChanges.Count == 0)
        {
            throw new TargetIneligibleException($"RenameSymbol produced no file changes for '{result.OldName}' -> '{result.NewName}'.");
        }

        // KNOWN, INTENTIONALLY CORRECT REFUSAL: renaming a member to a name the type already has with the same signature
        // makes the compile gate below reject the change with CS0111 (duplicate member) or CS0121 (ambiguous call). There
        // is no explicit collision check here or in BasicRefactoringEngine.RenameSymbolAsync; the gate produces the
        // refusal and CompilerErrorLookupHelper adds the CS0101/CS0111 hint. RenameSymbolTool is a rename, not a merge, so no
        // body-reconciliation policy exists to apply. Decision 13 in
        // docs/current/proposals/proposal_journal_digest_followup_decisions.md: do not re-investigate or "fix" this.
        // A renamed top-level type whose file is named after it takes the file along (IDE behaviour; eval run 113 T15: the model
        // read the old-stem file's new name and found nothing). The file move rides in the SAME apply as the symbol rename, so
        // it is atomic: a failure anywhere refuses the whole rename and writes nothing, never a renamed symbol in an old-named
        // file. Only the matching-stem declaration files move; if the target name is taken, that file stays and the response says why.
        string? solutionRoot = _workspaceManager.GetSolutionRoot();
        string RelativeOrAbsolute(FilePathWrapper path) => solutionRoot is null ? path.Absolute : Path.GetRelativePath(solutionRoot, path.Absolute);
        var changes = new DocumentChangeSet(result.PendingChanges);
        var fileMoves = new List<(FilePathWrapper From, FilePathWrapper To)>();
        var deletePaths = new List<FilePathWrapper>();
        var skippedMoveNotes = new List<string>();
        var committedForMoves = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        foreach (var (from, to, skipReason) in TypeFileRename.FindMatchingFiles(committedForMoves, symbol, result.NewName, solutionRoot))
        {
            if (!changes.TryGetValue(from, out var movedContent))
                continue;
            if (skipReason is not null)
            {
                skippedMoveNotes.Add($"'{RelativeOrAbsolute(from)}' is named after '{result.OldName}' but was not renamed: {skipReason}.");
                continue;
            }

            if (TypeFileRename.TargetExists(to) || changes.ContainsKey(to))
            {
                skippedMoveNotes.Add($"'{RelativeOrAbsolute(from)}' is named after '{result.OldName}' but was not renamed: '{RelativeOrAbsolute(to)}' already exists. Rename or delete that file first, then {ToolCallHint.Call("SyncTypeAndFilename")} to move this one.");
                continue;
            }

            deletePaths.AddRange(TypeFileRename.MoveInto(changes, from, to, movedContent));
            fileMoves.Add((from, to));
        }

        // The edit effect ("call X renamed Y to Z") is recorded just before the write chokepoint, which commits it only if the write
        // stands. NewFilePath is the symbol's declaring file after the rename: the moved-to path when this rename also moved that file
        // (the file move is recorded as a separate FileMoved effect per moved file).
        var renamedSymbol = symbol;
        var declaringPath = renamedSymbol.Locations.Where(l => l.IsInSource).Select(l => l.SourceTree!.FilePath).FirstInOrderOrDefault(p => !string.IsNullOrEmpty(p));
        var movedDeclaringPath = declaringPath is null ? null : fileMoves.Where(m => string.Equals(m.From.Absolute, declaringPath, StringComparison.OrdinalIgnoreCase)).Select(m => m.To.Absolute).FirstInOrderOrDefault();
        var effectFilePath = movedDeclaringPath ?? declaringPath;
        var effectNewFilePath = effectFilePath is null ? null : EditEffectNames.DisplayPath(effectFilePath, solutionRoot);
        void RecordRenameEffect()
        {
            // A symbol with no doc-comment id (parameter, local) records no Renamed effect: effects are keyed by simple name, and
            // such a name is never a Search(mode: symbol) target, so the note would only appear on unrelated later misses.
            if (renamedSymbol.GetDocumentationCommentId() is { } renamedId)
            {
                ToolCallContext.Current?.RecordEffect(
                    EditEffectKind.Renamed, EditEffectNames.Display(renamedSymbol), renamedId,
                    EditEffectNames.SimpleName(renamedSymbol.Name), result.NewName, null, effectNewFilePath);
            }
            foreach (var (from, to) in fileMoves)
            {
                ToolCallContext.Current?.RecordEffect(
                    EditEffectKind.FileMoved, EditEffectNames.DisplayPath(from.Absolute, solutionRoot), null,
                    Path.GetFileNameWithoutExtension(from.Absolute), null, null, EditEffectNames.DisplayPath(to.Absolute, solutionRoot));
            }
        }

        var apply = await ValidateAndApplyAsync(
            changes,
            $"Rename '{result.OldName}' to '{result.NewName}'.",
            "RenameSymbol", dryRun, returnDiff, cancellationToken: cancellationToken,
            deletePaths: deletePaths.Count == 0 ? null : deletePaths,
            recordEffects: RecordRenameEffect);

        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        // Remember the moves so a later read of the OLD path is told the new one (FileNotFoundMessage). A dry run moved nothing.
        if (!apply.DryRun)
        {
            foreach (var (from, to) in fileMoves)
                FileMoveMemory.Shared.Record(from.Absolute, to.Absolute, "RenameSymbol");
        }

        // fileRenamed is the first move; any further moves (same-named partial files in different folders) are named in the note.
        var fileRenamed = fileMoves.Count == 0 ? null : new RenameSymbolFileRenamed(RelativeOrAbsolute(fileMoves[0].From), RelativeOrAbsolute(fileMoves[0].To));
        var fileRenameNotes = fileMoves.Skip(1).Select(m => $"Also renamed '{RelativeOrAbsolute(m.From)}' to '{RelativeOrAbsolute(m.To)}'.").Concat(skippedMoveNotes).ToList();
        // TODO: migrate to Hints (typed hints slot)
        string? fileRenameNote = fileRenameNotes.Count == 0 ? null : string.Join(" ", fileRenameNotes);

        // Residual mentions: return only a small summary (owner ruling D2); the full rows are stored once as an Envelope
        // large result and reached through the per-bucket GetLargeResult calls in residualMentions.details.
        ResidualMentionsView? residualView = null;
        string? residualNote = null;
        if (result.ResidualMentions is { Count: > 0 } residualMentions)
        {
            string? detailResultId = await ResidualMentionDetailStore.StoreAsync(residualMentions, _workspaceManager.GetSolutionRoot(), cancellationToken);
            residualView = ResidualMentionSummarizer.Summarize(residualMentions, result.OldName, detailResultId);
            // TODO: migrate to Hints (typed hints slot)
            residualNote = ResidualMentionSummarizer.Note(result.OldName, residualMentions.Count, detailResultId is not null);
        }

        // H2 R3: a model followed a RenameSymbol with an edit of a call site the rename had already rewritten (stale oldContent). The
        // rewritten call sites are returned as typed rows (RewrittenFileSites, up to 5 per file) in callSites, and the result carries a
        // DoNotRepeat hint saying they are done. Not for a dry run: nothing was rewritten.
        IReadOnlyList<RewrittenFileSites>? callSites = null;
        if (!apply.DryRun)
        {
            // the committed solution still holds the pre-rename texts here (read before the apply above).
            var sites = await RenameLifter.RewrittenCallSitesAsync(committedForMoves, result.PendingChanges, cancellationToken, fileMoves.ToDictionary(m => m.From, m => m.To), solutionRoot);
            callSites = sites.Count == 0 ? null : sites;

            // H3: remember the old and new text of each rewritten line, so a later ReplaceSnippet whose oldContent still has the old text is told so.
            // The written files' older rows are stale now (this write replaced them), so forget them first.
            // A file this rename moved is keyed by its new path: that is the path a later edit names.
            foreach (var writtenPath in result.PendingChanges.Keys)
                RewrittenLineMemory.Shared.Forget(writtenPath.ToString());
            var rewrittenRows = new Dictionary<string, IReadOnlyList<(int Line, string OldText, string NewText)>>(
                await RenameLifter.RewrittenLinePairsAsync(committedForMoves, result.PendingChanges, cancellationToken), StringComparer.OrdinalIgnoreCase);
            foreach (var (from, to) in fileMoves)
            {
                RewrittenLineMemory.Shared.Forget(to.Absolute);
                if (rewrittenRows.Remove(from.ToString(), out var movedRows))
                    rewrittenRows[to.Absolute] = movedRows;
            }

            RewrittenLineMemory.Shared.Remember("RenameSymbol", rewrittenRows);
        }

        // Deliberately not wired into ForPossiblyLargeDataAsync: this
        // already returns rich custom SuccessData (oldName/newName/residualMentions/updatedHandle) instead
        // of a bare AppliedChangeSummary, and newName is caller-supplied verbatim -> there is no
        // separate "new content" fragment the offload mechanism would add value for.
        var view = new RenameSymbolView(
                apply.ChangeId,
                apply.DryRun,
                apply.Diff,
                result.OldName,
                result.NewName,
                result.PendingChanges.Count,
                result.UpdatedHandle,
                residualView,
                residualNote,
                docCommentIdNote,
                fileRenamed,
                fileRenameNote,
                callSites,
                result.Counterparts.Count == 0 ? null : result.Counterparts,
                apply.OtherData is { Count: > 0 } ? apply.OtherData : null)
        {
            ResponseHints = callSites is null ? null : [new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)]
        };
        return writeTarget is null ? view : writeTarget.WithFinding(view);
    }

    // RenameSymbol's snippet route: the symbol that symbolName names inside contextSnippet, or the error to return.
    private async Task<(Microsoft.CodeAnalysis.ISymbol? Symbol, SymbolHandle Handle, ResultError? Error)> ResolveRenameTargetBySnippetAsync(
        FilePathWrapper resolvedPath,
        string filePath,
        string? projectName,
        string contextSnippet,
        string? lineBefore,
        string? lineAfter,
        string symbolName,
        string newName,
        bool renameCounterparts,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var document = DocumentLookup.RequireDocument(solution, resolvedPath);
            // projectName only picks which copy of a file linked into several projects is read; otherwise the file decides.
            if (!string.IsNullOrEmpty(projectName) && document.FilePath is { } documentPath)
            {
                var copies = solution.GetDocumentIdsWithFilePath(documentPath);
                if (copies.Length > 1)
                {
                    var project = ProjectLookup.RequireProject(solution, projectName, ignoreCase: false);
                    var copy = copies.FirstOrDefault(id => id.ProjectId == project.Id);
                    if (copy is null)
                    {
                        // The refusal names the projects that do contain the file, each with the ready call that reads it through them.
                        var containing = copies.Select(id => solution.GetProject(id.ProjectId)!.Name).ToList();
                        var readyCalls = containing.Select(name => RenameSnippetCall(
                            filePath, contextSnippet, symbolName, newName, name, lineBefore, lineAfter, renameCounterparts, dryRun));
                        throw new InvalidArgumentException(
                            $"{RenameSymbolMessages.ProjectDoesNotContainFile(filePath, projectName, string.Join(", ", containing))} {RenameSymbolMessages.ReadyCallsLead}\n{string.Join("\n", readyCalls)}");
                    }

                    document = solution.GetDocument(copy)!;
                }
            }

            var symbol = await SnippetSymbolLocator.FindNamedSymbolInSnippetAsync(
                document, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken);
            if (symbol is null)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var text = await document.GetTextAsync(cancellationToken);
                var match = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);
                var names = root!.DescendantTokens(new Microsoft.CodeAnalysis.Text.TextSpan(match.Start, match.Length))
                    .Where(t => t.RawKind == (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.IdentifierToken)
                    .Select(t => t.ValueText)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                var identifiers = names.Count == 0 ? "none" : string.Join(", ", names);
                var message = names.Contains(symbolName)
                    ? RenameSymbolMessages.NameNotDeclaredInSource(filePath, contextSnippet, symbolName, identifiers)
                    : RenameSymbolMessages.NameNotInSnippet(filePath, contextSnippet, symbolName, identifiers);
                message += " " + ToolCallHint.Call("ReadFile", ("filePath", filePath));
                return (null, default, ToolErrorDetail.ToResultError(new NotFoundException(message, MissingTargetKinds.Symbol, symbolName), "RenameSymbol"));
            }

            // The handle names the project that declares the symbol, which differs from the snippet's project when it is used across projects.
            var declaringProjectName = solution.GetProject(symbol.ContainingAssembly, cancellationToken)?.Name ?? document.Project.Name;
            return (symbol, new SymbolHandle(declaringProjectName, symbol.GetDocumentationCommentId() ?? string.Empty), null);
        }
        catch (AmbiguousTargetException ex) when (ex.Snippet is null && ex.Candidates is { Count: > 0 })
        {
            // Several symbols share the name inside the snippet: keep the candidate rows and add one ready call per row.
            var calls = ex.Candidates.Select(candidate => RenameSnippetCall(
                candidate.FilePath, candidate.ContextSnippet, symbolName, newName, projectName: null,
                candidate.LineBefore, lineAfter: null, renameCounterparts, dryRun));
            var augmented = new AmbiguousTargetException(
                $"{ex.Message} {RenameSymbolMessages.ReadyCallsLead}\n{string.Join("\n", calls)}", ex.Candidates);
            return (null, default, ToolErrorDetail.ToResultError(augmented, "RenameSymbol"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "RenameSymbol failed to resolve '{SymbolName}' in '{FilePath}'", symbolName, filePath);
            return (null, default, ToolErrorMapper.ToResultError(ex, _workspaceManager, "RenameSymbol"));
        }
    }

    // One ready RenameSymbol call on the snippet route, built from the request's own arguments so the retry is a single call.
    private static string RenameSnippetCall(
        string filePath,
        string contextSnippet,
        string symbolName,
        string newName,
        string? projectName,
        string? lineBefore,
        string? lineAfter,
        bool renameCounterparts,
        bool dryRun)
    {
        var pairs = new List<(string Name, string Value)>
        {
            ("filePath", filePath),
            ("contextSnippet", contextSnippet),
            ("symbolName", symbolName),
            ("newName", newName),
        };
        if (projectName is not null)
        {
            pairs.Add(("projectName", projectName));
        }

        if (lineBefore is not null)
        {
            pairs.Add(("lineBefore", lineBefore));
        }

        if (lineAfter is not null)
        {
            pairs.Add(("lineAfter", lineAfter));
        }

        if (!renameCounterparts)
        {
            pairs.Add(("renameCounterparts", "false"));
        }

        if (dryRun)
        {
            pairs.Add(("dryRun", "true"));
        }

        return ToolCallHint.Call("RenameSymbol", pairs.ToArray());
    }

    public async Task<object> MethodSignature(
        ToolCallReason reason,
        string filePath,
        MethodParameterAction operation,
        string methodName,
        string? paramName = null,
        string? paramType = null,
        string? defaultValue = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default,
        bool nullDefault = false)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        if (operation == MethodParameterAction.view)
        {
            var parameters = await _signatureEditEngine.GetMethodParametersAsync(filePathResolved, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            return new MethodSignatureViewResult(parameters);
        }

        var togglesParams = operation is MethodParameterAction.addParams or MethodParameterAction.removeParams;
        var argumentError = togglesParams
            ? (paramType != null || defaultValue != null || nullDefault ? $"MethodSignature: operation '{operation}' does not take paramType, defaultValue or nullDefault." : null)
            : string.IsNullOrEmpty(paramName) ? $"MethodSignature: paramName is required for operation '{operation}'."
            : operation == MethodParameterAction.add && string.IsNullOrEmpty(paramType) ? "MethodSignature: paramType is required for operation 'add'."
            : nullDefault && defaultValue != null ? "MethodSignature: nullDefault and defaultValue are mutually exclusive - pass only one."
            : nullDefault && operation != MethodParameterAction.add ? $"MethodSignature: nullDefault is only valid for operation 'add', not '{operation}'."
            : null;
        if (argumentError != null)
        {
            throw new InvalidArgumentException(argumentError);
        }

        DocumentChangeSet changes;
        string description;
        if (togglesParams)
        {
            // addParams/removeParams do not take autoStage into account: they always go to the shared apply below.
            var toggled = await _signatureEditEngine.AddRemoveParamsAsync(filePathResolved, methodName, operation == MethodParameterAction.addParams, string.IsNullOrEmpty(paramName) ? null : paramName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            if (toggled.Outcome == EditOutcome.AlreadyInTargetState)
            {
                return writeTarget.WithFinding(AppliedChangeSummary.From(null, null, [], toggled.Message, validated: false));
            }

            changes = toggled.Changes;
            description = toggled.Message;
        }
        else
        {
            DocumentEditResult updated;
            if (operation == MethodParameterAction.add)
            {
                updated = await _signatureEditEngine.AddMethodParameterAsync(filePathResolved, methodName, paramName!, paramType!, defaultValue, contextSnippet, lineBefore, lineAfter, cancellationToken, nullDefault);
                changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            }
            else
            {
                updated = await _signatureEditEngine.RemoveMethodParameterAsync(filePathResolved, methodName, paramName!, contextSnippet, lineBefore, lineAfter, cancellationToken);
                changes = updated.Changes;
            }

            description = operation == MethodParameterAction.add
                ? $"Added parameter '{paramType} {paramName}{(nullDefault ? " = null" : defaultValue != null ? $" = {defaultValue}" : "")}' to '{methodName}' in {Path.GetFileName(filePathResolved)}."
                : $"Removed parameter '{paramName}' from '{methodName}' in {Path.GetFileName(filePathResolved)}, updating {changes.Count - 1} call site(s).";
            if (!autoStage)
            {
                return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, changes, cancellationToken), null, changes.Keys.ToList(), description, dryRun: false, diff: null, changedContent: changes, validated: false));
            }
        }

        var apply = await ValidateAndApplyAsync(changes, description, "MethodSignature", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        return writeTarget.WithFinding(AppliedChangeSummary.From(apply, changes.Keys.ToList(), description, changedContent: changes, validated: true));
    }

    public async Task<AppliedChangeSummary> ChangeAccessibility(
        ToolCallReason reason,
        string filePath,
        string targetName,
        AccessibilityLevel accessibility,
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
        var updated = await _signatureEditEngine.ChangeAccessibilityAsync(filePathResolved, targetName, accessibility, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
        if (!autoStage)
        {
            var noStageAccessibilityKeyword = accessibility switch
            {
                AccessibilityLevel.protectedInternal => "protected internal",
                AccessibilityLevel.privateProtected => "private protected",
                _ => accessibility.ToString()
            };
            var noStageChanges = string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
            return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), $"Change accessibility of '{targetName}' to '{noStageAccessibilityKeyword}'.", dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
        }

        var accessibilityKeyword = accessibility switch
        {
            AccessibilityLevel.protectedInternal => "protected internal",
            AccessibilityLevel.privateProtected => "private protected",
            _ => accessibility.ToString()
        };
        var changes = new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, $"Change accessibility of '{targetName}' to '{accessibilityKeyword}'.", "ChangeAccessibility", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);
        // ChangedContent is dropped centrally by AppliedChangeSummary for a real apply; the new text is just the accessibility keyword the caller passed in.
        return writeTarget.WithFinding(AppliedChangeSummary.From(apply, [filePathResolved], $"Changed accessibility of '{targetName}' to '{accessibilityKeyword}' in {Path.GetFileName(filePathResolved)}.", workspaceVersion: _workspaceManager.WorkspaceVersion, changedContent: changes, validated: true));
    }

    public async Task<object> ConstructorParameter(
        ToolCallReason reason,
        string filePath,
        AddRemoveViewAction operation,
        string className,
        string? paramName = null,
        string? paramType = null,
        string? fieldName = null,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        bool autoStage = true,
        bool dryRun = false,
        bool returnDiff = false,
        CancellationToken cancellationToken = default, string? defaultValue = null, bool nullDefault = false, Dictionary<string, string>? callSiteFixups = null)
    {
        if (callSiteFixups is { Count: > 0 } && operation != AddRemoveViewAction.add)
        {
            throw new InvalidArgumentException($"ConstructorParameter: callSiteFixups is only valid for operation 'add', not '{operation}'.");
        }

        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        if (operation == AddRemoveViewAction.view)
        {
            var parameters = await _signatureEditEngine.GetConstructorParametersAsync(filePath: filePathResolved, className, contextSnippet, lineBefore, lineAfter, cancellationToken);
            return new ConstructorParameterViewResult(parameters);
        }

        if (string.IsNullOrEmpty(paramName))
        {
            throw new InvalidArgumentException($"ConstructorParameter: paramName is required for operation '{operation}'.");
        }

        if (operation == AddRemoveViewAction.add && string.IsNullOrEmpty(paramType))
        {
            throw new InvalidArgumentException("ConstructorParameter: paramType is required for operation 'add'.");
        }

        if (nullDefault && defaultValue != null)
        {
            throw new InvalidArgumentException("ConstructorParameter: nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        if (nullDefault && operation != AddRemoveViewAction.add)
        {
            throw new InvalidArgumentException($"ConstructorParameter: nullDefault is only valid for operation 'add', not '{operation}'.");
        }

        DocumentEditResult updated;
        string resolvedFieldName;
        AddConstructorParameterCascadeResult? cascade = null;
        if (operation == AddRemoveViewAction.add)
        {
            if (callSiteFixups is { Count: > 0 })
            {
                cascade = await _signatureEditEngine.AddConstructorParameterWithCallSitesAsync(filePathResolved, className, paramName, paramType!, callSiteFixups, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken);
                updated = cascade.ClassEdit;
            }
            else
            {
                updated = await _signatureEditEngine.AddConstructorParameterAsync(filePathResolved, className, paramName, paramType!, fieldName, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken, defaultValue: defaultValue, nullDefault: nullDefault);
            }

            // updated.Message carries "// paramName='x', fieldName='_x'" on success -> surface the
            // resolved field name explicitly since it may differ from what the caller passed
            // (see fieldName/paramName collision disambiguation in AddConstructorParameterAsync).
            resolvedFieldName = updated.Message is { Length: > 0 } msg
                && System.Text.RegularExpressions.Regex.Match(msg, "fieldName='([^']*)'") is { Success: true } m
                ? m.Groups[1].Value
                : $"_{char.ToLower(paramName[0])}{paramName[1..]}";
        }
        else
        {
            updated = await _signatureEditEngine.RemoveConstructorParameterAsync(filePathResolved, className, paramName, contextSnippet, lineBefore, lineAfter, cancellationToken);
            resolvedFieldName = updated.Message is { Length: > 0 } msg
                && System.Text.RegularExpressions.Regex.Match(msg, "fieldName='([^']*)'") is { Success: true } m
                ? m.Groups[1].Value
                : "";
        }

        if (!autoStage)
        {
            var noStageDescription = operation == AddRemoveViewAction.add
                ? $"Added '{paramType} {paramName}{(nullDefault ? " = null" : defaultValue != null ? $" = {defaultValue}" : "")}' DI parameter to '{className}' in {Path.GetFileName(filePathResolved)}, backed by field '{resolvedFieldName}'." + (updated.ConstructorCreated ? " The class had no instance constructor, so a public constructor was created." : string.Empty)
                : $"Removed '{paramName}' DI parameter from '{className}' in {Path.GetFileName(filePathResolved)}."
                    + (updated.BackingFieldRemoved ? $" Also removed unused backing field '{resolvedFieldName}'." : "");
            var noStageChanges = cascade?.Changes ?? (string.IsNullOrEmpty(updated.UpdatedText)
                ? new DocumentChangeSet()
                : new DocumentChangeSet { [filePathResolved] = updated.UpdatedText });
            return writeTarget.WithFinding(AppliedChangeSummary.From(await ValidateAndApplyHelper.ComputeLineChangesAsync(_workspaceManager, noStageChanges, cancellationToken), null, noStageChanges.Keys.ToList(), noStageDescription, dryRun: false, diff: null, changedContent: noStageChanges.Count == 0 ? null : noStageChanges, validated: false));
        }

        var description = operation == AddRemoveViewAction.add
            ? $"Added '{paramType} {paramName}{(nullDefault ? " = null" : defaultValue != null ? $" = {defaultValue}" : "")}' DI parameter to '{className}' in {Path.GetFileName(filePathResolved)}, backed by field '{resolvedFieldName}'." + (updated.ConstructorCreated ? " The class had no instance constructor, so a public constructor was created." : string.Empty)
            : $"Removed '{paramName}' DI parameter from '{className}' in {Path.GetFileName(filePathResolved)}."
                + (updated.BackingFieldRemoved ? $" Also removed unused backing field '{resolvedFieldName}'." : "");

        if (cascade is { CallSitesUpdated: > 0 } || cascade is { CallSitesLeftToDefault: > 0 })
        {
            description += $" Added the new argument at {cascade.CallSitesUpdated} call site(s) across {cascade.Changes.Count} file(s)" + (cascade.CallSitesLeftToDefault > 0 ? $"; {cascade.CallSitesLeftToDefault} site(s) left on the default value." : ".");
        }

        var changes = cascade?.Changes ?? new DocumentChangeSet { [filePathResolved] = updated.UpdatedText };
        var apply = await ValidateAndApplyAsync(changes, description, "ConstructorParameter", dryRun, returnDiff, cancellationToken: cancellationToken);
        if (apply.Error is not null)
            throw new ResultErrorException(apply.Error);

        return writeTarget.WithFinding(AppliedChangeSummary.From(apply, changes.Keys.ToList(), description, changedContent: changes, validated: true));
    }

    public async Task<object> ParameterEdit(
        ToolCallReason reason,
        ParameterEditOperation operation,
        string filePath,
        MethodParameterAction action,
        string? methodName,
        string? className,
        string? paramName,
        string? paramType,
        string? fieldName,
        string? defaultValue,
        bool nullDefault,
        Dictionary<string, string>? callSiteFixups,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        bool dryRun,
        bool returnDiff,
        CancellationToken ct)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        const bool autoStage = true;
        switch (operation)
        {
            case ParameterEditOperation.method:
                {
                    RejectForeignParams("method", ("className", className is not null), ("fieldName", fieldName is not null), ("callSiteFixups", callSiteFixups is not null));

                    if (string.IsNullOrEmpty(methodName))
                    {
                        throw InvalidArgument("operation 'method' requires 'methodName'.");
                    }

                    var missing = MissingForAction(action, paramName, paramType);
                    if (missing is not null)
                    {
                        throw InvalidArgument($"operation 'method', action '{action}' requires {missing}.");
                    }

                    return await MethodSignature(reason, filePath, action, methodName, paramName, paramType, defaultValue, contextSnippet, lineBefore, lineAfter, autoStage, dryRun, returnDiff, ct, nullDefault);
                }

            case ParameterEditOperation.constructor:
                {
                    RejectForeignParams("constructor", ("methodName", methodName is not null));

                    if (string.IsNullOrEmpty(className))
                    {
                        throw InvalidArgument("operation 'constructor' requires 'className'.");
                    }

                    if (action is MethodParameterAction.addParams or MethodParameterAction.removeParams)
                    {
                        throw InvalidArgument($"action '{action}' applies to operation 'method' only.");
                    }

                    var missing = MissingForAction(action, paramName, paramType);
                    if (missing is not null)
                    {
                        throw InvalidArgument($"operation 'constructor', action '{action}' requires {missing}.");
                    }

                    // add, remove and view share their numeric values between the two enums.
                    return await ConstructorParameter(reason, filePath, (AddRemoveViewAction)(int)action, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, autoStage, dryRun, returnDiff, ct, defaultValue, nullDefault, callSiteFixups);
                }

            default:
                throw InvalidArgument($"Unhandled operation '{operation}'. Valid values: {string.Join(", ", Enum.GetNames<ParameterEditOperation>())}.");
        }
    }

    // add needs paramName and paramType, remove needs paramName, the others need neither; null when nothing is missing.
    private static string? MissingForAction(MethodParameterAction action, string? paramName, string? paramType)
    {
        bool needsName = action is MethodParameterAction.add or MethodParameterAction.remove && string.IsNullOrEmpty(paramName);
        bool needsType = action == MethodParameterAction.add && string.IsNullOrEmpty(paramType);
        return (needsName, needsType) switch
        {
            (true, true) => "'paramName' and 'paramType'",
            (true, false) => "'paramName'",
            (false, true) => "'paramType'",
            _ => null,
        };
    }

    // Names every supplied param that belongs to the other operation, so a wrong subset fails before delegation.
    private static void RejectForeignParams(string operationName, params (string Name, bool Present)[] foreign)
    {
        var present = foreign.Where(p => p.Present).Select(p => $"'{p.Name}'").ToList();
        if (present.Count > 0)
        {
            throw InvalidArgument($"operation '{operationName}' does not take {string.Join(", ", present)}; see the 'operation' description for the params each operation takes.");
        }
    }

    private static InvalidArgumentException InvalidArgument(string message) => new($"ParameterEdit: {message}");
}
