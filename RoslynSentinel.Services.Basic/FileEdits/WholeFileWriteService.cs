using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.NamespaceEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.WorkspaceManagement;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;

namespace RoslynSentinel.Services.Basic.FileEdits;

public class WholeFileWriteService
{
    private readonly SymbolNavigationEngine _symbolNavigationEngine;    // Added by AddConstructorParameter
    private readonly IWorkspaceManager _workspaceManager;
    private readonly IFileSystem _fileSystem;
    private readonly ValidationEngine _validationEngine;
    private readonly DiffEngine _diffEngine;
    private readonly ILogger _logger;
    private readonly IEdgeGateLeaseSource? _edgeGateLeaseSource;
    private readonly ValidateAndApplyService _validateAndApply;

    public WholeFileWriteService(IWorkspaceManager workspaceManager, ValidationEngine validationEngine, DiffEngine diffEngine, ILogger logger, SymbolNavigationEngine symbolNavigationEngine, ValidateAndApplyService validateAndApply, IEdgeGateLeaseSource? edgeGateLeaseSource = null)
    {
        _edgeGateLeaseSource = edgeGateLeaseSource;
        _workspaceManager = workspaceManager;
        _fileSystem = workspaceManager.FileSystemOrDisk();
        _validationEngine = validationEngine;
        _diffEngine = diffEngine;
        _logger = logger;
        _symbolNavigationEngine = symbolNavigationEngine;
        _validateAndApply = validateAndApply;
    }
    public async Task<object> WriteFileTool(
    ToolCallReason reason,
    WriteFileOperation operation,
    string filePath,
    string content,
    bool validateOnApply = true,
    CancellationToken cancellationToken = default)
    {
        // Only a replace names a file that must already exist, so only it resolves a bare name to the loaded file; a create keeps its path-only behaviour (and still refuses an existing file).
        var writeTarget = operation is WriteFileOperation.ReplaceFile or WriteFileOperation.Replace
            ? await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken)
            : new WriteTargetPath(_workspaceManager.ResolveFromWire(filePath), null);
        FilePathWrapper filePathResolved = writeTarget.Path;
        bool exists = _fileSystem.FileExists(filePathResolved);
        if (operation is WriteFileOperation.CreateFile or WriteFileOperation.Create && exists)
        {
            throw new InvalidArgumentException($"WriteFile: '{filePathResolved}' already exists. Use operation=ReplaceFile to overwrite an existing file.");
        }

        var directory = Path.GetDirectoryName((string)filePathResolved);
        if (!string.IsNullOrEmpty(directory) && !_fileSystem.DirectoryExists(directory))
        {
            _fileSystem.CreateDirectory(directory);
        }

        // For ReplaceFile, normalize the new content to the policy EOL (resolver).
        // For CreateFileTool, leave the content as-is (new files use their provided EOL).
        var normalizedContent = content;
        if (exists)
        {
            // NOTE: reads disk, not the workspace document, on purpose: the text only picks the target EOL of the file being overwritten, which may be outside every project.
            // TODO: this and the other FileIoHelper.ReadAllTextIfExistsAsync reads of the two file-edit services still bypass IFileSystem
            var existingText = await FileIoHelper.ReadAllTextIfExistsAsync(filePathResolved, cancellationToken);
            if (!string.IsNullOrEmpty(existingText))
            {
                var targetEol = _workspaceManager.ResolveEol((string)filePathResolved, existingText);
                normalizedContent = EolUtilities.NormalizeEol(content, targetEol);
            }
        }

        var changes = new DocumentChangeSet { [filePathResolved] = normalizedContent };
        ApplyChangesResult result;
        IReadOnlyList<OtherDataItem>? nearMissFindings = null;
        try
        {
            result = await _workspaceManager.ApplyProposedChangesAsync(changes, validateChanges: validateOnApply, cancellationToken: cancellationToken, operationLabel: "WriteFile", staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale, reportCompileErrors: !validateOnApply);
        }
        catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
        {
            var report = ex.Failure.Diagnostics;
            var nearMissFix = await NearMissAutoCorrector.TryAutoCorrectAsync(_workspaceManager, changes, report, "WriteFile", StaleReadPolicy.RefuseIfObservedStale, cancellationToken);
            if (nearMissFix?.ApplyResult is not { } correctedResult)
            {
                var rejection = await EditImpactGate.RejectionAsync(_workspaceManager, changes, report, "WriteFile: this content would introduce new compiler errors - not written to disk. Fix the issue(s) below and retry:\n",
                    renamedAway => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, editedFilePaths: changes.Keys.Select(k => (string)k).ToList(), renamedAwayNames: renamedAway),
                    cancellationToken);
                throw WriteRefusal.ToException(rejection with { OtherData = nearMissFix?.RefusalNotes, Facts = [.. rejection.Facts, .. CompileRefusalRetry.FactsFor(ex)] });
            }

            result = correctedResult;
            changes = new DocumentChangeSet(nearMissFix.CorrectedChanges);
            nearMissFindings = nearMissFix.Findings;
        }

        var changeId = Guid.NewGuid().ToString("n")[..8];
        var blobWrite = await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, exists ? "replace_file" : "create_file", result, blobChangeId: changeId);
        var strippedResult = result with { PreImages = null, ChangeId = blobWrite.Written ? changeId : null, OtherData = OtherDataItem.Merge(result.OtherData, nearMissFindings) };
        return writeTarget.WithFinding(strippedResult);
    }

    public async Task<object> DeleteFileTool(
    ToolCallReason reason,
    string filePath,
    bool validateOnApply = true,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);

        // DeleteFile shares the text edit tools' rule (NonProjectFile.Classify), so an existing file outside the solution root is refused.
        // No solution (null): Classify sees no project documents.
        Solution? solution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);

        var status = NonProjectFile.Classify(solution, _workspaceManager.GetSolutionRoot(), filePathResolved);
        if (status == NonProjectFileStatus.Missing)
        {
            throw await DeleteFileMissAsync(filePathResolved, filePath, cancellationToken);
        }

        if (status == NonProjectFileStatus.OutsideSolutionRoot)
        {
            var notFound = FileNotFoundMessage.Compose((string)filePathResolved, Array.Empty<FileCandidate>(), solution?.Projects.Count() ?? 0);
            throw new NotFoundException(notFound.Message, MissingTargetKinds.File) { Facts = notFound.Facts };
        }

        await RecordDeleteEffectsAsync(filePath, filePathResolved, cancellationToken);
        ApplyChangesResult result;
        try
        {
            result = await _workspaceManager.ApplyProposedChangesAsync(
                changes: [],
                validateChanges: validateOnApply,
                cancellationToken: cancellationToken,
                deletePaths: [filePathResolved],
                operationLabel: "DeleteFile",
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale,
                reportCompileErrors: !validateOnApply);
        }
        catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
        {
            var report = ex.Failure.Diagnostics;
            var rejection = await EditImpactGate.RejectionAsync(_workspaceManager, new DocumentChangeSet(), report, "DeleteFile: deleting this file would introduce new compiler errors - nothing was deleted. Files that use each other's declarations each fail this check when deleted one at a time.\n",
                renamedAway => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, renamedAwayNames: renamedAway),
                cancellationToken, deletePaths: [filePathResolved]);
            throw WriteRefusal.ToException(rejection with { Facts = [.. rejection.Facts, .. CompileRefusalRetry.FactsFor(ex)] });
        }

        var changeId = Guid.NewGuid().ToString("n")[..8];
        var blobWrite = await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "delete_file", result, blobChangeId: changeId);
        var strippedResult = result with { PreImages = null, ChangeId = blobWrite.Written ? changeId : null };
        return strippedResult;
    }

    // The most similar existing files a DeleteFile miss offers as retries.
    private const int MaxDeleteFileCandidates = 3;

    // Facts for a DeleteFile target that is not a file on disk: what was checked, similar files that do exist (loaded solution only,
    // at most MaxDeleteFileCandidates, each with a RetryInputsHint) or the no-similar-name fact. Returns the exception to throw.
    private async Task<SentinelException> DeleteFileMissAsync(FilePathWrapper filePathResolved, string wirePath, CancellationToken cancellationToken)
    {
        var path = (string)filePathResolved;
        // No solution (null): the wire path is never resolved, so the cause is the missing solution, not a missing file.
        Solution? solution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);
        if (solution is null)
        {
            return new SolutionNotLoadedException($"DeleteFile: no solution is loaded, so '{wirePath}' was not resolved to a path and no file was checked.");
        }

        var parts = new List<string>
    {
        _fileSystem.DirectoryExists(path)
            ? $"DeleteFile: '{path}' is a directory, not a file; this tool deletes single files."
            : $"DeleteFile: '{path}' does not exist on disk.",
        $"Searched {solution.Projects.Count()} loaded project(s) by exact path, bare file name and similar file name; path comparison ignores case.",
    };
        var candidates = DocumentLookup.FindFileCandidates(solution, path).Where(c => _fileSystem.FileExists(c.Path)).Take(MaxDeleteFileCandidates).ToList();
        if (candidates.Count == 0)
        {
            parts.Add("No existing file in the solution has a similar name.");
        }

        var facts = new List<IEngineHint>(candidates.Count);
        foreach (var candidate in candidates)
        {
            parts.Add($"Did you mean '{candidate.Path}'?");
            facts.Add(new RetryInputsHint(new Dictionary<string, string> { ["filePath"] = candidate.Path }, []));
        }

        return new NotFoundException(string.Join(" ", parts), MissingTargetKinds.File) { Facts = facts };
    }

    // Edit effect emitter for DeleteFile (see EditEffect). DeleteFile calls the write chokepoint directly (there is no dry run), which commits the
    // pending effects only when the delete stands and drops them otherwise. Records one Removed effect per top-level type the file declares (so a
    // lookup by type name finds the file that held it, with the deleted file as NewFilePath), then FileDeleted: SymbolDisplay is the path as the
    // caller passed it and SimpleName its file name without extension. Fail-open: a failed fact lookup costs the note, never the delete.
    private async Task RecordDeleteEffectsAsync(string filePathAsPassed, FilePathWrapper filePathResolved, CancellationToken cancellationToken)
    {
        if (OperationContext.Current is not { } context)
        {
            return;
        }

        try
        {
            // the committed solution still holds the file's declarations (read before the delete).
            var committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var types = await DeleteFileEditEffectFacts.DescribeDeclaredTypesAsync(committed, filePathResolved, cancellationToken);
            var path = EditEffectNames.DisplayPath(filePathResolved.Absolute, _workspaceManager.GetSolutionRoot());
            foreach (var (display, docId, simpleName) in types)
            {
                context.RecordEffect(EditEffectKind.Removed, display, docId, simpleName, newName: null, newContainer: null, path);
            }

            context.RecordEffect(EditEffectKind.FileDeleted, filePathAsPassed, symbolDocId: null, Path.GetFileNameWithoutExtension(filePathAsPassed), newName: null, newContainer: null, path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "DeleteFile could not record its edit effects for '{FilePath}'; the delete proceeds.", filePathAsPassed);
        }
    }

    public async Task<NamespaceChangeView> MoveFileTool(
        ToolCallReason reason,
        // Deliberate deviation from the single-path pattern (plan P9): a list parameter cannot carry the Consumes/ExternalInputRequired tags (they tag top-level
        // parameters only), so each pair's two paths are validated here and the item schema text rides on the FileMovePair properties ([BatchItemField]).
        List<FileMovePair> moves,
        MoveFileNamespaceHandling namespaceHandling,
        bool dryRun = false,
        // Owner exception to the mandatory-parameter rule (plan D3, R3): both default to false so the tool never widens project references or visibility unasked.
        bool addProjectReferences = false,
        bool addInternalsVisibleTo = false,
        bool movableSubsetOnly = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (moves is null || moves.Count == 0)
            {
                throw new InvalidArgumentException($"MoveFile: {nameof(moves)} is empty. Options: pass one pair of {MoveFileParameterNames.SourcePath} and {MoveFileParameterNames.DestinationPath} per file or folder to move. Nothing was moved.");
            }

            Solution solution;
            try
            {
                solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            }
            catch (SolutionNotLoadedException)
            {
                throw new SolutionNotLoadedException($"MoveFile: no solution is loaded, so the {moves.Count} move pair(s) were not resolved to paths and nothing was moved.") { Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState) };
            }

            var resolved = new List<FileMovePair>(moves.Count);
            for (var i = 0; i < moves.Count; i++)
            {
                var pair = moves[i];
                if (pair is null || string.IsNullOrWhiteSpace(pair.SourcePath) || string.IsNullOrWhiteSpace(pair.DestinationPath))
                {
                    throw new InvalidArgumentException($"MoveFile: {nameof(moves)}[{i}] needs both {MoveFileParameterNames.SourcePath} and {MoveFileParameterNames.DestinationPath}. Nothing was moved.");
                }

                resolved.Add(new FileMovePair
                {
                    SourcePath = _workspaceManager.ResolveFromWire(pair.SourcePath).Absolute,
                    DestinationPath = _workspaceManager.ResolveFromWire(pair.DestinationPath).Absolute
                });
            }

            // A non-.cs file (a folder pair is judged by the files it expands to, below) accepts only keep.
            var namedNonCs = namespaceHandling == MoveFileNamespaceHandling.keep
                ? null
                : resolved.Select(p => p.SourcePath).FirstInOrderOrDefault(p => !_fileSystem.DirectoryExists(p) && !IsCSharpPath(p));
            string NotCSharp(string path) => $"MoveFile: namespaceHandling '{namespaceHandling}' does not apply to '{path}', which is not a .cs file; non-.cs files accept only 'keep'. Nothing was moved.";
            if (namedNonCs is not null && namespaceHandling != MoveFileNamespaceHandling.copyAndObsolete)
            {
                throw new InvalidArgumentException(NotCSharp(namedNonCs));
            }

            // movableSubsetOnly: the step rewrites `resolved` to the files that move; the whole normal route below then runs on them (nothing is written by the step).
            // copyAndObsolete takes no subset; its branch below refuses the combination through the keep decision.
            var leftBehind = movableSubsetOnly && namespaceHandling != MoveFileNamespaceHandling.copyAndObsolete
                ? (await MoveFileSubsetStep.PlanAsync(resolved, solution, addProjectReferences, _workspaceManager.GetSolutionRoot(), cancellationToken))?.LeftBehind
                : null;

            var plan = await MoveSetPlanner.ExpandAndCheckAsync(new MoveSetRequest(resolved), cancellationToken);
            if (plan.Moves.Count == 0)
            {
                throw new InvalidArgumentException("MoveFile: the move set expands to no files; a folder pair moves the files inside the folder (bin/ and obj/ are skipped), and this folder holds none. Nothing was moved.");
            }

            if (namespaceHandling == MoveFileNamespaceHandling.copyAndObsolete)
            {
                // Every refusal from here to the write goes through this, so namespaceHandling keep is offered only for a move that passes with it.
                async Task<ResultError> WithKeep(ResultError refusal)
                {
                    var outcome = await WithCopyKeepOutcomeAsync(refusal, plan, solution, addProjectReferences, addInternalsVisibleTo, cancellationToken);
                    // The keep check covers the whole set, so with movableSubsetOnly the retry also has to turn it off to be the checked call.
                    return movableSubsetOnly ? WithMovableSubsetOff(outcome) : outcome;
                }

                async Task<Exception> RefusalAsync(string message) =>
                    WriteRefusal.ToException(await WithKeep(new ResultError(FailureCode.InvalidArgument, message)));

                if (movableSubsetOnly)
                {
                    throw await RefusalAsync($"MoveFile: {MoveFileParameterNames.MovableSubsetOnly} does not apply to namespaceHandling '{namespaceHandling}', which moves one file and keeps the original. Nothing was moved.");
                }

                if (namedNonCs is not null)
                {
                    throw await RefusalAsync(NotCSharp(namedNonCs));
                }

                if (dryRun)
                {
                    // The copyAndObsolete engine has no dry-run mode, so a dry run would write.
                    throw await RefusalAsync($"MoveFile: dryRun does not apply to namespaceHandling '{namespaceHandling}', which always writes. Nothing was moved.");
                }

                if (plan.Moves.Count != 1)
                {
                    throw await RefusalAsync($"MoveFile: namespaceHandling '{namespaceHandling}' applies to a set that expands to exactly one .cs file; this set expands to {plan.Moves.Count} files. Nothing was moved.");
                }

                var only = plan.Moves[0];
                if (!IsCSharpPath(only.Source.Absolute))
                {
                    throw await RefusalAsync(NotCSharp(only.Source.Absolute));
                }

                await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
                // The copyAndObsolete engine keeps its own checks and operation name (copy_and_obsolete_file): the original stays, so the blob must not read as a move.
                return new NamespaceChangeView(await MoveFileCopyAndObsolete.RunAsync(_workspaceManager, _validationEngine, _symbolNavigationEngine, _logger, solution, only.Source, only.Destination, plan.Changes[only.Destination], WithKeep, cancellationToken, _validateAndApply));
            }

            plan = await MoveSetPlanner.CheckProjectsAndCollectFactsAsync(plan, solution, cancellationToken);
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            string Display(FilePathWrapper path) => EditEffectNames.DisplayPath(path.Absolute, solutionRoot);
            var movesText = DescribeMoves(plan.Moves, Display);

            // D3: the project edges the set needs. With a toggle off each needed edge is a fact; with a toggle on and an edge found, the edge gate below runs.
            var gateFacts = new List<MoveFact>();
            var cycles = new List<(NeededProjectEdge Edge, IReadOnlyList<MoveSetReference> Rows)>();
            var edges = await AnalyzeEdgesAsync(plan, solution, addProjectReferences, addInternalsVisibleTo, gateFacts, cycles, cancellationToken);
            if (addProjectReferences && cycles.Count > 0)
            {
                throw MoveFileCycleRefusal.Refusal(movesText, cycles, plan.Moves, solutionRoot);
            }

            var gateEdges = edges.Where(e => e.Kind == ProjectEdgeKind.ProjectReference ? addProjectReferences : addInternalsVisibleTo).ToList();
            if (FindProjectWithoutFile(solution, gateEdges) is { } fileless)
            {
                throw new InvalidArgumentException($"MoveFile: project '{fileless}' has no project file on disk, so the needed edge cannot be added to it. Nothing was moved. Options: leave {MoveFileParameterNames.AddProjectReferences} and {MoveFileParameterNames.AddInternalsVisibleTo} false and add the edge by hand.");
            }

            // update: the namespace change is planned on the post-move candidate and merged into the plan, so everything below applies it as part of the one move change set.
            var updateOutsideFiles = new List<FilePathWrapper>();
            var updateFindings = new List<OtherDataItem>();
            string? updateSummary = null;
            // The sources as the namespace update leaves them and the spellings it made stale, for the residual-mention report.
            Solution? renamed = null;
            IReadOnlyList<QualifiedNameChange> staleNames = [];
            if (namespaceHandling == MoveFileNamespaceHandling.update)
            {
                // The namespace update rewrites the references found; a plain move (keep) rewrites none.
                await SolutionRestoreAdvisor.RequireRestoredAsync(_workspaceManager, cancellationToken);
                var composed = await ComposeNamespaceUpdateAsync(plan, solution, gateEdges, addProjectReferences, addInternalsVisibleTo, (changed, names) => (renamed, staleNames) = (changed, names), cancellationToken);
                if (composed.Plan is not { } updatedPlan)
                {
                    throw WriteRefusal.ToException(composed.Error!);
                }

                plan = updatedPlan;
                updateOutsideFiles = composed.OutsideFiles;
                updateFindings = composed.Findings;
                updateSummary = composed.Summary;
            }

            ApplyOutcome apply;
            try
            {
                apply = gateEdges.Count > 0
                    ? await ApplyWithEdgeGateAsync(plan, gateEdges, addProjectReferences, addInternalsVisibleTo, dryRun, gateFacts, cancellationToken)
                    : await ApplyMoveAsync(plan, plan.Changes, dryRun, null, cancellationToken);
            }
            catch (Exception ex) when (ex is IWriteFailure)
            {
                var failed = (IWriteFailure)ex;

                // The compile gate's own text says what broke; the projects are added so a cross-project move names both ends.
                var prefix = failed.ErrorCode == FailureCode.ValidationFailed
                    ? $"MoveFile: moving {movesText} would break the build; nothing was moved. "
                    : null;

                // The edge gate's second window miss: the failure came from a check that ran without the added references; OtherData carries the fact.
                var added = LiftMoveFacts(gateFacts.Where(f => f.Kind == MoveFactKind.WorkspaceChangedDuringGate).ToList());

                // A missing edge usually breaks the compile, so the failure carries the edge and the parameter that adds it.
                added.AddRange(LiftMoveFacts(gateFacts.Where(f => f.Kind is MoveFactKind.MissingProjectReference or MoveFactKind.MissingInternalsVisibleTo or MoveFactKind.EdgeWouldCloseCycle or MoveFactKind.MissingPackageReference).ToList()));

                if (prefix is null && added.Count == 0)
                {
                    throw;
                }

                throw failed.With(prefix, added);
            }

            if (!apply.DryRun)
            {
                // A later read of an old path is told the new one. Recorded after the write stands (not in recordEffects, which runs before the chokepoint can still refuse).
                foreach (var move in plan.Moves)
                {
                    FileMoveMemory.Shared.Record(move.Source.Absolute, move.Destination.Absolute, "MoveFile");
                }
            }

            // The source folders a folder-pair move emptied are removed once the write stands (a dry run only reports them). UndoChange needs no folder record: restoring a
            // moved file writes it back, and the write creates its parent directory.
            var emptiedFolders = FindEmptiedSourceFolders(plan);
            var removedFolders = apply.DryRun ? emptiedFolders : RemoveFolders(emptiedFolders);
            var (planFacts, folderFindings, removedRoots) = ResolveSourceFolderFacts(plan.Facts, removedFolders, apply.DryRun);

            var description = $"{(apply.DryRun ? "Would move" : "Moved")} {movesText}; {updateSummary ?? "the text moved unchanged (namespaceHandling keep)."}";
            if (removedRoots.Count > 0)
            {
                description += $" {(apply.DryRun ? "Would remove" : "Removed")} the emptied source folder(s) {string.Join(", ", removedRoots.Select(r => $"'{r}'"))}.";
            }

            // The kept-namespace fact is also in the description (callers read it there); every fact is lifted to a finding below.
            foreach (var kept in plan.Facts.Where(f => f.Kind == MoveFactKind.KeptNamespace && f.Detail is not null))
            {
                description += " " + kept.Detail;
            }

            // The edge gate's facts (project file edits, pending reload) are also in the description; every fact is lifted to a finding below.
            foreach (var edgeFact in gateFacts.Where(f => f.Kind is MoveFactKind.CsprojEdgeAdded or MoveFactKind.ReloadPending && f.Detail is not null))
            {
                description += $" Note: {edgeFact.Detail}";
            }

            var affectedFiles = plan.Moves.SelectMany(m => new[] { m.Source, m.Destination }).ToList();
            affectedFiles.AddRange(updateOutsideFiles);
            if (!apply.DryRun && gateFacts.Any(f => f.Kind == MoveFactKind.CsprojEdgeAdded))
            {
                // The gate wrote these project files in the same change as the move.
                foreach (var projectName in gateEdges.Select(e => e.FromProject).Distinct())
                {
                    if (ProjectLookup.FindProject(solution, projectName)?.FilePath is { } csprojPath)
                    {
                        affectedFiles.Add(_workspaceManager.ResolveFromWire(csprojPath));
                    }
                }
            }

            var extraItems = LiftMoveFacts(planFacts.Concat(gateFacts).ToList()).Concat(folderFindings).Concat(updateFindings).ToList();
            var summary = AppliedChangeSummary.From(apply, affectedFiles, description, returnDiffDeclared: false);
            var reported = summary with { OtherData = OtherDataItem.Merge(summary.OtherData, extraItems) };
            var view = await NamespaceChangeView.CreateAsync(reported, renamed, staleNames, solutionRoot, cancellationToken);
            return leftBehind is { Count: > 0 } ? view with { LeftBehind = leftBehind } : view;
        }
        catch (MoveSetRefusedException refused) when (refused.Offenders.Any(o => o.Reason == MoveOffenderReason.Missing))
        {
            // A missing source also carries the file lookup fact, so a next step is rendered; message and offenders are kept.
            var missing = refused.Offenders.Where(o => o.Reason == MoveOffenderReason.Missing).FirstInOrder();
            throw new MoveSetRefusedException(refused.Message, refused.Offenders)
            {
                Facts = [.. refused.Facts, TargetNotFoundHint.From(MissingTargetKinds.File, missing.Path)]
            };
        }
    }

    private static bool IsCSharpPath(string path) => string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase);

    // One move as the description and the compile-gate refusal name it, with both projects; several moves are listed up to a cap.
    private static string DescribeMoves(IReadOnlyList<PlannedFileMove> moves, Func<FilePathWrapper, string> display)
    {
        const int maxListed = 20;
        string One(PlannedFileMove move) =>
            $"'{display(move.Source)}' (project '{move.SourceProjectName ?? "(no loaded project)"}') to '{display(move.Destination)}' (project '{move.DestinationProjectName ?? "(no loaded project)"}')";

        if (moves.Count == 1)
        {
            return One(moves[0]);
        }

        var listed = string.Join(", ", moves.Take(maxListed).Select(One));
        return $"{moves.Count} files: {listed}{(moves.Count > maxListed ? $" and {moves.Count - maxListed} more" : string.Empty)}";
    }

    // The one place a planner fact becomes a wire finding: the fact's own detail when it has one, else its kind and subject.
    private static List<OtherDataItem> LiftMoveFacts(IReadOnlyList<MoveFact> facts) =>
        facts.Select(fact => new OtherDataItem(
                "MoveFile",
                fact.Detail ?? $"{fact.Kind}: {fact.Subject}",
                fact.Kind is MoveFactKind.MissingProjectReference or MoveFactKind.MissingInternalsVisibleTo or MoveFactKind.MissingPackageReference
                    or MoveFactKind.EdgeWouldCloseCycle or MoveFactKind.WorkspaceChangedDuringGate
                    ? FindingSeverity.Warning
                    : FindingSeverity.Info))
            .ToList();

    // The source folders a folder-pair move empties, deepest first: each folder on the path from a moved file's folder up to its pair's source root whose every remaining
    // entry is a moved file or an already-emptied subfolder, and that no destination lands in. A file the move did not take (a non-moved file, obj/bin), or a pre-existing empty
    // subfolder, keeps its folder and every parent. Works before the write (dry run) and after it (the moved files are gone).
    private List<string> FindEmptiedSourceFolders(MoveSetPlanResult plan)
    {
        var emptied = new List<string>();
        if (plan.SourceFolders is not { Count: > 0 } sourceFolders)
        {
            return emptied;
        }

        static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        static bool IsUnder(string path, string folder) => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        var roots = sourceFolders.Select(Normalize).ToList();
        var movedSources = new HashSet<string>(plan.Moves.Where(m => m.FromFolderPair).Select(m => Normalize(m.Source.Absolute)), StringComparer.OrdinalIgnoreCase);
        var destinations = plan.Moves.Select(m => Normalize(m.Destination.Absolute)).ToList();
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in movedSources)
        {
            foreach (var root in roots.Where(r => IsUnder(source, r)))
            {
                for (var folder = Path.GetDirectoryName(source); folder is not null && (string.Equals(folder, root, StringComparison.OrdinalIgnoreCase) || IsUnder(folder, root)); folder = Path.GetDirectoryName(folder))
                {
                    candidates.Add(folder);
                }
            }
        }

        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in candidates.OrderByDescending(f => f.Length))
        {
            if (!_fileSystem.DirectoryExists(folder) || destinations.Any(d => IsUnder(d, folder)))
            {
                continue;
            }

            var holdsOther = _fileSystem.EnumerateFileSystemEntries(folder)
                .Any(entry => _fileSystem.DirectoryExists(entry) ? !removed.Contains(Normalize(entry)) : !movedSources.Contains(Normalize(entry)));
            if (!holdsOther)
            {
                removed.Add(folder);
                emptied.Add(folder);
            }
        }

        return emptied;
    }

    // Deletes the folders (deepest first, as FindEmptiedSourceFolders orders them) and returns those actually removed. A folder that gained an entry since the check, or that
    // cannot be deleted, stays; the move itself already stands, so this never fails the call.
    private List<string> RemoveFolders(List<string> folders)
    {
        var removed = new List<string>();
        foreach (var folder in folders)
        {
            try
            {
                _fileSystem.DeleteEmptyDirectory(folder);
                removed.Add(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "MoveFile left the emptied source folder '{Folder}' in place.", folder);
            }
        }

        return removed;
    }

    // The planner's EmptySourceFolderLeft fact assumes a folder is never removed. A source root that was (or, in a dry run, would be) removed becomes an Info finding naming it
    // and its emptied subfolders; a root that stays keeps the fact with the reason.
    private static (List<MoveFact> Facts, List<OtherDataItem> RemovedFindings, List<string> RemovedRoots) ResolveSourceFolderFacts(IReadOnlyList<MoveFact> planFacts, List<string> removedFolders, bool dryRun)
    {
        static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var removed = new HashSet<string>(removedFolders.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var facts = new List<MoveFact>(planFacts.Count);
        var findings = new List<OtherDataItem>();
        var removedRoots = new List<string>();
        foreach (var fact in planFacts)
        {
            if (fact.Kind != MoveFactKind.EmptySourceFolderLeft)
            {
                facts.Add(fact);
                continue;
            }

            var root = Normalize(fact.Subject);
            var subfolders = removed.Count(folder => folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            var subfolderText = subfolders > 0 ? $" and {subfolders} emptied subfolder(s)" : string.Empty;
            if (removed.Contains(root))
            {
                removedRoots.Add(fact.Subject);
                findings.Add(new OtherDataItem("MoveFile", $"{(dryRun ? "would remove" : "removed")} the source folder '{fact.Subject}'{subfolderText}: the move emptied it.", FindingSeverity.Info));
            }
            else
            {
                facts.Add(fact with { Detail = $"the source folder '{fact.Subject}' is left in place: it still holds a file or folder the move did not take.{(subfolders > 0 ? $" {(dryRun ? "Would remove" : "Removed")} {subfolders} emptied subfolder(s) inside it." : string.Empty)}" });
            }
        }

        return (facts, findings, removedRoots);
    }

    // namespaceHandling update (plan D6, thin composition): the ChangeNamespace planner reads the documents of a solution, so it runs on the candidate the move set produces (moved files at
    // their destinations, sources removed, plus the edge gate's added references when those toggles are on), and its rewrite of the moved files and of the callers outside the set is merged
    // into the plan's changes. The returned plan then goes through the one apply every MoveFile path shares: one compile check, one change set, one UndoChange. Nothing is written here.
    // A result with a null Plan carries the refusal in Error.
    private async Task<(MoveSetPlanResult? Plan, List<FilePathWrapper> OutsideFiles, List<OtherDataItem> Findings, string? Summary, ResultError? Error)> ComposeNamespaceUpdateAsync(
        MoveSetPlanResult plan, Solution committed, IReadOnlyList<NeededProjectEdge> gateEdges, bool addProjectReferences, bool addInternalsVisibleTo, Action<Solution, IReadOnlyList<QualifiedNameChange>> reportStaleNames, CancellationToken cancellationToken)
    {
        var outsideFiles = new List<FilePathWrapper>();
        var findings = new List<OtherDataItem>();
        // The planner's kept-namespace facts say the opposite of what this mode does.
        var factsWithoutKept = plan.Facts.Where(f => f.Kind != MoveFactKind.KeptNamespace).ToList();
        // This is the compile check of the same move with the namespaces kept: its errors say whether a keep retry can work.
        var (keptReport, candidate) = await CompileKeptMoveAsync(plan, committed, gateEdges, addProjectReferences, addInternalsVisibleTo, cancellationToken);

        var moves = new List<NamespaceMove>();
        foreach (var move in plan.Moves.Where(m => IsCSharpPath(m.Destination.Absolute)))
        {
            var documentId = candidate.GetDocumentIdsWithFilePath(move.Destination.Absolute).AnyOneOrDefault();
            if (documentId is null || candidate.GetDocument(documentId) is not { } document)
            {
                continue;
            }

            var declared = await DeclaredNamespaces.InDocumentAsync(document, cancellationToken);
            if (declared is not [var firstDeclared, ..])
            {
                findings.Add(new OtherDataItem("MoveFile", $"'{move.Destination.Absolute}' declares no top-level type, so it was left out of the namespace update.", FindingSeverity.Info));
                continue;
            }

            if (FolderNamespace.Expected(document.Project, move.Destination) is not { } target)
            {
                return (null, outsideFiles, findings, null, WithKeepOutcome(new ResultError(FailureCode.PreconditionNotMet, $"MoveFile: project '{document.Project.Name}' has no project file path, so the namespace its folders give '{move.Destination.Absolute}' cannot be derived. Nothing was moved."), keptReport));
            }

            // A file whose types sit in several namespaces is passed with one that differs from the target, so the planner's own refusal for it fires.
            moves.Add(new NamespaceMove(move.Destination, declared.AnyOneOrDefault(ns => !string.Equals(ns, target, StringComparison.Ordinal)) ?? firstDeclared, target));
        }

        if (moves.Count == 0)
        {
            return (plan with { Facts = factsWithoutKept }, outsideFiles, findings, "no moved .cs file declares a type, so no namespace was updated (namespaceHandling update).", null);
        }

        var targetNames = moves.Select(m => m.NewNamespace).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var targetText = targetNames is [var single] ? $"'{single}'" : $"one of {targetNames.Count} namespaces ({string.Join(", ", targetNames.Take(5).Select(n => $"'{n}'"))}{(targetNames.Count > 5 ? ", ..." : string.Empty)})";
        CallerRewriteResult rewrite;
        try
        {
            rewrite = await ChangeNamespaceEngine.PlanAsync(new ChangeNamespaceRequest(moves) { AllowSeveralTargets = true }, candidate, cancellationToken);
        }
        catch (SentinelException ex)
        {
            var refusal = ToolErrorDetail.ToResultError(ex, "MoveFile");
            // The planner works on the in-memory candidate only, so every refusal of it is about the namespace change, which keep leaves out.
            return (null, outsideFiles, findings, null, WithKeepOutcome(refusal with { Message = $"MoveFile: namespaceHandling update could not plan the namespace change: {refusal.Message} Nothing was moved." }, keptReport));
        }

        reportStaleNames(ChangeNamespaceEngine.WithRewrites(candidate, rewrite.Files), rewrite.StaleNames);

        var merged = new DocumentChangeSet();
        merged.Merge(plan.Changes);
        foreach (var file in rewrite.Files)
        {
            merged[file.FilePath] = file.NewText;
            if (!plan.Changes.ContainsKey(file.FilePath))
            {
                outsideFiles.Add(file.FilePath);
            }
        }

        // A workspace document's text carries no BOM and the write is verbatim: a caller outside the set gets the BOM of its file on disk put back (the moved files already carry theirs).
        merged = await MoveFileCopyAndObsolete.WithDiskBomsAsync(merged, outsideFiles, cancellationToken);
        findings.AddRange(rewrite.Notes.Select(fact => new OtherDataItem("MoveFile", fact, FindingSeverity.Info)));

        var changedFiles = moves.Count(m => !string.Equals(m.OldNamespace, m.NewNamespace, StringComparison.Ordinal));
        var summary = changedFiles == 0
            ? "every moved .cs file already declares the namespace its destination folder gives, so no namespace changed (namespaceHandling update)."
            : $"{changedFiles} moved .cs file(s) now declare {targetText}, the namespace their destination folder gives (namespaceHandling update): {rewrite.Files.Count} file(s) rewritten, {rewrite.Files.Sum(f => f.ReferencesRewritten)} reference(s) updated{(outsideFiles.Count > 0 ? $", {outsideFiles.Count} of them outside the move set" : string.Empty)}.";
        if (rewrite.DanglingUsings is { Count: > 0 } dangling)
        {
            summary += $" {dangling.Count} using directive(s) of the old namespace bound to nothing after the move ({dangling.Count(d => d.Resolution == DanglingUsingResolution.Removed)} removed, the rest are global usings left as written).";
        }

        return (plan with { Changes = merged, Facts = factsWithoutKept }, outsideFiles, findings, summary, null);
    }

    // A refusal of the namespace update names the keep retry only when that move compiles; else it says why keep is refused too.
    private static ResultError WithKeepOutcome(ResultError refusal, DiagnosticReport kept)
    {
        if (!kept.IsError)
        {
            var keepRetry = new RetryInputsHint(new Dictionary<string, string> { [MoveFileParameterNames.NamespaceHandling] = nameof(MoveFileNamespaceHandling.keep) }, []);
            return refusal with { Facts = [.. refusal.Facts, keepRetry] };
        }

        var first = kept.Diagnostics.FirstInOrderOrDefault(_ => true);
        var example = first is null ? string.Empty : $" (for example {first.Id} in '{first.FilePath.Absolute}': {first.Message})";
        return refusal with { Message = $"{refusal.Message} namespaceHandling keep is refused for this move too: with the namespaces kept it introduces {kept.Diagnostics.Count} compiler error(s){example}." };
    }

    private static ResultError WithMovableSubsetOff(ResultError refusal) =>
    refusal with
    {
        Facts = [.. refusal.Facts.Select(fact => fact is RetryInputsHint hint && hint.Set.ContainsKey(MoveFileParameterNames.NamespaceHandling)
                ? hint with { Set = new Dictionary<string, string>(hint.Set) { [MoveFileParameterNames.MovableSubsetOnly] = "false" } }
                : fact)]
    };

    // The compile check of a move with the namespaces kept, against the committed solution plus the edge gate's added references. Nothing is written.
    private static Task<ValidationCandidateResult> CompileKeptMoveAsync(
        MoveSetPlanResult plan, Solution committed, IReadOnlyList<NeededProjectEdge> gateEdges, bool addProjectReferences, bool addInternalsVisibleTo, CancellationToken cancellationToken)
    {
        var baseline = gateEdges.Count > 0 ? MoveSetEdgeAnalyzer.AugmentBaseline(committed, gateEdges, addProjectReferences, addInternalsVisibleTo) : committed;
        return ValidationEngine.ValidateChangesAgainstBaselineAsync(committed, baseline, plan.Changes, plan.DeletePaths, cancellationToken);
    }

    // The one place that decides whether a copyAndObsolete refusal offers namespaceHandling keep. The same move is run through what the keep path refuses on
    // (project check, project edges under the caller's two toggles, compile) without writing, so the retry is offered only when that call passes them.
    // Runs on the refusal path only.
    private async Task<ResultError> WithCopyKeepOutcomeAsync(
        ResultError refusal, MoveSetPlanResult plan, Solution committed, bool addProjectReferences, bool addInternalsVisibleTo, CancellationToken cancellationToken)
    {
        ResultError Refused(string why) => refusal with { Message = $"{refusal.Message} namespaceHandling keep is refused for this move too: {why}" };

        try
        {
            var kept = await MoveSetPlanner.CheckProjectsAndCollectFactsAsync(plan, committed, cancellationToken);
            IReadOnlyList<NeededProjectEdge> gateEdges = [];
            if (addProjectReferences || addInternalsVisibleTo)
            {
                var cycles = new List<(NeededProjectEdge Edge, IReadOnlyList<MoveSetReference> Rows)>();
                var edges = await AnalyzeEdgesAsync(kept, committed, addProjectReferences, addInternalsVisibleTo, [], cycles, cancellationToken);
                if (addProjectReferences && cycles.Count > 0)
                {
                    return Refused($"a project reference it needs, '{cycles[0].Edge.FromProject}' to '{cycles[0].Edge.ToProject}', would close a project cycle.");
                }

                gateEdges = edges.Where(e => e.Kind == ProjectEdgeKind.ProjectReference ? addProjectReferences : addInternalsVisibleTo).ToList();
                if (FindProjectWithoutFile(committed, gateEdges) is { } fileless)
                {
                    return Refused($"project '{fileless}' has no project file on disk, so the needed edge cannot be added to it.");
                }
            }

            var compiled = await CompileKeptMoveAsync(kept, committed, gateEdges, addProjectReferences, addInternalsVisibleTo, cancellationToken);
            return WithKeepOutcome(refusal, compiled.Report);
        }
        catch (SentinelException ex)
        {
            return Refused(ToolErrorDetail.ToResultError(ex, "MoveFile").Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The refusal still has to reach the caller; only the keep offer is dropped.
            _logger.LogWarning(ex, "MoveFile could not check namespaceHandling keep for a copyAndObsolete refusal");
            return refusal with { Message = $"{refusal.Message} Whether namespaceHandling keep works for this move could not be checked ({ex.GetType().Name})." };
        }
    }

    /// <summary>
    /// Test seam for the MoveFile edge gate (plan Step 26, D13(e)): runs between the gate's compile and its apply on each attempt, so a test can move the workspace
    /// inside that window (for example a foreign write) and exercise the retry. Null in production. Set per tool instance (precedent: PersistentWorkspaceManager.PostWriteFoldOverride).
    /// </summary>
    internal Func<CancellationToken, Task>? BetweenEdgeGateAndApply
    {
        get; set;
    }

    // D3: the project edges the move set needs, found on the committed solution. Facts are added to `facts`: package references and cycles always, and one
    // MissingProjectReference / MissingInternalsVisibleTo per needed edge whose toggle is off. Returns every needed edge (both kinds; the toggles are applied by the caller).
    private async Task<IReadOnlyList<NeededProjectEdge>> AnalyzeEdgesAsync(
        MoveSetPlanResult plan, Solution committed, bool addProjectReferences, bool addInternalsVisibleTo, List<MoveFact> facts,
        List<(NeededProjectEdge Edge, IReadOnlyList<MoveSetReference> Rows)> cycles, CancellationToken cancellationToken)
    {
        if (!plan.Moves.Any(m => IsCSharpPath(m.Source.Absolute) && m.SourceProjectName is not null && m.DestinationProjectName is not null
                && !string.Equals(m.SourceProjectName, m.DestinationProjectName, StringComparison.Ordinal)))
        {
            return [];
        }

        try
        {
            var analysis = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(plan, committed, cancellationToken);
            var edges = analysis.Accepted;
            foreach (var cyclic in analysis.Cyclic)
            {
                cycles.Add((cyclic, MoveFileCycleRefusal.RowsFor(cyclic, analysis.References, plan.Moves)));
                facts.Add(new MoveFact(
                    MoveFactKind.EdgeWouldCloseCycle,
                    $"{cyclic.FromProject} -> {cyclic.ToProject}",
                    $"a ProjectReference from '{cyclic.FromProject}' to '{cyclic.ToProject}' would close a project cycle, because '{cyclic.ToProject}' already depends on '{cyclic.FromProject}': {cyclic.Reason}"));
            }

            facts.AddRange(analysis.PackageFacts);
            foreach (var edge in edges)
            {
                if (edge.Kind == ProjectEdgeKind.ProjectReference && !addProjectReferences)
                {
                    facts.Add(new MoveFact(
                        MoveFactKind.MissingProjectReference,
                        $"{edge.FromProject} -> {edge.ToProject}",
                        $"project '{edge.FromProject}' needs a ProjectReference to '{edge.ToProject}': {edge.Reason} Option: {MoveFileParameterNames.AddProjectReferences} true adds it to the project file in the same undoable change."));
                }
                else if (edge.Kind == ProjectEdgeKind.InternalsVisibleTo && !addInternalsVisibleTo)
                {
                    facts.Add(new MoveFact(
                        MoveFactKind.MissingInternalsVisibleTo,
                        $"{edge.FromProject} -> {edge.ToProject}",
                        $"project '{edge.FromProject}' needs to grant InternalsVisibleTo '{edge.ToProject}': {edge.Reason} Option: {MoveFileParameterNames.AddInternalsVisibleTo} true adds it to the project file in the same undoable change."));
                }
            }

            return edges;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !addProjectReferences && !addInternalsVisibleTo)
        {
            // With both toggles off the analysis only adds facts; the compile gate still judges the move itself, so a failed analysis must not fail an otherwise valid move.
            _logger.LogWarning(ex, "MoveFile edge analysis failed; the move continues without edge facts");
            return [];
        }
    }

    // The first project (by name) among the edges' projects whose project file cannot be edited: the referencing or granting project, and for a ProjectReference the referenced one (its path becomes the Include).
    private string? FindProjectWithoutFile(Solution committed, IReadOnlyList<NeededProjectEdge> edges)
    {
        var names = edges.Select(e => e.FromProject)
            .Concat(edges.Where(e => e.Kind == ProjectEdgeKind.ProjectReference).Select(e => e.ToProject))
            .Distinct();
        return names.FirstInOrderOrDefault(name => ProjectLookup.FindProject(committed, name)?.FilePath is not { } path || !_fileSystem.FileExists(path));
    }

    // The change set plus one spliced project file per project that gains an edge. The csproj is read as bytes and its text goes in verbatim (the Step 25 contract), keyed by its path, so
    // the chokepoint writes it in the same change as the move (one changeId, one UndoChange) and treats it as a structural write (full reload). A project the committed solution no longer has is skipped,
    // as AugmentBaseline skips it.
    private async Task<DocumentChangeSet> WithCsprojEdgesAsync(DocumentChangeSet changes, Solution committed, IReadOnlyList<NeededProjectEdge> edges, CancellationToken cancellationToken)
    {
        var withEdges = new DocumentChangeSet(changes);
        foreach (var edgesOfProject in edges.GroupBy(e => e.FromProject))
        {
            if (ProjectLookup.FindProject(committed, edgesOfProject.Key)?.FilePath is not { } csprojPath)
            {
                continue;
            }

            var directory = Path.GetDirectoryName(csprojPath)!;
            var bytes = await _fileSystem.ReadAllBytesAsync(csprojPath, cancellationToken);
            var text = CsprojEdgeWriter.Splice(
                bytes,
                edgesOfProject.ToList(),
                referenced => Path.GetRelativePath(directory, ProjectLookup.FindProject(committed, referenced)!.FilePath!).Replace('/', '\\'),
                receiver => ProjectLookup.FindProject(committed, receiver) is { } receiverProject ? MoveSetEdgeAnalyzer.ReceiverAssemblyName(receiverProject) : receiver);
            if (!string.Equals(text, System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal))
            {
                withEdges[_workspaceManager.ResolveFromWire(csprojPath)] = text;
            }
        }

        return withEdges;
    }

    private Func<DiagnosticReport, CancellationToken, Task<ValidationFailureText>> MoveValidationFailureDescriber(IReadOnlyDictionary<FilePathWrapper, string> changes) =>
        (report, cancellationToken) => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, editedFilePaths: changes.Keys.Select(k => (string)k).ToList());

    // The edit-impact describer plus the grouped-refusal wrapper (Step 15): the same text, plus one structured item that groups the errors by the set file they bind to.
    private Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>> MoveEditImpactDescriber(
        MoveSetPlanResult plan, IReadOnlyDictionary<FilePathWrapper, string> changes) =>
        async (report, ct) =>
        {
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var inner = EditImpactGate.Describer(_workspaceManager, changes, null, plan.DeletePaths);
            var impact = await inner(report, ct);
            var setGroups = MoveSetErrorGrouper.Group(report, plan.Moves);
            if (setGroups.Count == 0)
            {
                return impact;
            }

            // Facts and options only. A file already in moves is never offered for adding: its first error is the block reason.
            var builder = new System.Text.StringBuilder(impact.Text ?? string.Empty);
            foreach (var group in setGroups)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                if (!group.OutsideSet)
                {
                    builder.Append($"Compile errors ({group.Diagnostics.Count}) bind to {EditEffectNames.DisplayPath(group.FilePath, solutionRoot)} (in the move set, already in moves), first: {group.Diagnostics[0].TrimEnd('.')}.");
                    continue;
                }

                var outside = report.Diagnostics
                    .Where(d => d.Severity == "Error" && !plan.Moves.Any(m => PathComparison.Comparer.Equals(m.Destination.Absolute, d.FilePath.Absolute) || PathComparison.Comparer.Equals(m.Source.Absolute, d.FilePath.Absolute)))
                    .Select(d => EditEffectNames.DisplayPath(d.FilePath.Absolute, solutionRoot))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (outside.Count == 0)
                {
                    builder.Append($"Compile errors ({group.Diagnostics.Count}) bind to files already in moves, first: {group.Diagnostics[0].TrimEnd('.')}.");
                    continue;
                }

                var listed = string.Join(", ", outside.Take(10).Select(f => $"'{f}'")) + (outside.Count > 10 ? $" and {outside.Count - 10} more" : string.Empty);
                builder.Append($"Compile errors ({group.Diagnostics.Count}) bind to {outside.Count} file(s) outside the move set: {listed}, first: {group.Diagnostics[0].TrimEnd('.')}. Option: add them to moves.");
            }

            var items = new List<object>(impact.StructuredDetail ?? Array.Empty<object>()) { setGroups };
            return impact with { Text = builder.ToString(), StructuredDetail = items };
        };

    // One FileMoved effect per pair; recorded by the helper just before the chokepoint, which commits them only if the write stands.
    private Action RecordMoveEffects(MoveSetPlanResult plan) => () =>
    {
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        foreach (var move in plan.Moves)
        {
            OperationContext.Current?.RecordEffect(
                EditEffectKind.FileMoved,
                EditEffectNames.DisplayPath(move.Source.Absolute, solutionRoot),
                null,
                Path.GetFileNameWithoutExtension(move.Source.Absolute),
                null,
                null,
                EditEffectNames.DisplayPath(move.Destination.Absolute, solutionRoot));
        }
    };

    // The one apply call every MoveFile path shares. verbatim: the decoded text (BOM kept as a leading U+FEFF) is written back byte-exact; no EOL or BOM normalization, every other chokepoint guard still applies.
    // preValidatedAgainst: the committed solution the edge gate compiled this exact set against (with its added edges); null compiles as usual.
    private Task<ApplyOutcome> ApplyMoveAsync(
        MoveSetPlanResult plan, IReadOnlyDictionary<FilePathWrapper, string> changes, bool dryRun, Solution? preValidatedAgainst, CancellationToken cancellationToken) =>
        _validateAndApply.ValidateAndApplyAsync(
            _validationEngine, _workspaceManager, _logger, changes, MoveFileOperation.Name,
            dryRun: dryRun,
            cancellationToken: cancellationToken,
            deletePaths: plan.DeletePaths,
            describeValidationFailure: MoveValidationFailureDescriber(changes),
            describeEditImpact: MoveEditImpactDescriber(plan, changes),
            recordEffects: RecordMoveEffects(plan),
            verbatim: true,
            preValidatedAgainst: preValidatedAgainst,
            createsFiles: true);

    // True while the committed solution is still the instance the gate worked from.
    private async Task<bool> CommittedIsAsync(Solution committed, CancellationToken cancellationToken) =>
        ReferenceEquals(await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken), committed);

    // D13 (plan Step 26): compile the set against the committed solution plus the needed edges, and on a pass write the csproj edits and the move as ONE change.
    // The lease (a real apply only) is taken here, in this method, because its fallback flow identity is an AsyncLocal that only flows down from the method that set it:
    // the holder's own apply then passes the chokepoint wait. One automatic retry when the workspace moved between compile and apply; a second miss returns the refusal plus a fact.
    private async Task<ApplyOutcome> ApplyWithEdgeGateAsync(
        MoveSetPlanResult plan, IReadOnlyList<NeededProjectEdge> edges, bool addReferences, bool addInternalsVisibleTo, bool dryRun, List<MoveFact> facts, CancellationToken cancellationToken)
    {
        EdgeGateLease.Holder? holder = null;
        try
        {
            if (!dryRun && _edgeGateLeaseSource?.Lease is { } lease)
            {
                try
                {
                    holder = await lease.AcquireAsync(cancellationToken);
                }
                catch (TimeoutException ex)
                {
                    // TODO: this edge-gate WriteLockBusy carries no OtherAgentHint holder fact; EdgeGateLease records only the holder's tool name.
                    var busy = new ResultError(FailureCode.WriteLockBusy, $"MoveFile: {ex.Message} Nothing was moved. Option: retry in a moment.");
                    throw new WriteRejectedException(busy, new WriteFailure(busy.Message, new Dictionary<FilePathWrapper, string>()));
                }
            }

            IWriteFailure? last = null;
            var workspaceChanged = new MoveFact(MoveFactKind.WorkspaceChangedDuringGate, "workspace", "the workspace changed during the call; the check ran without the added references; a retry recomputes them.");
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                var committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var augmented = MoveSetEdgeAnalyzer.AugmentBaseline(committed, edges, addReferences, addInternalsVisibleTo);
                var compiled = await ValidationEngine.ValidateChangesAgainstBaselineAsync(committed, augmented, plan.Changes, plan.DeletePaths, cancellationToken);
                if (compiled.Report.IsError)
                {
                    var rejection = await _validateAndApply.BuildValidationRejectionAsync(
                        MoveFileOperation.Name, compiled.Report, plan.Changes, _workspaceManager, MoveValidationFailureDescriber(plan.Changes), MoveEditImpactDescriber(plan, plan.Changes), cancellationToken);
                    var rejected = new WriteRejectedException(rejection, new WriteFailure(rejection.Message, new Dictionary<FilePathWrapper, string>(), Diagnostics: compiled.Report) { Facts = rejection.Facts });
                    last = rejected;
                    if (await CommittedIsAsync(committed, cancellationToken))
                    {
                        throw rejected;    // a genuine error: the workspace did not move during the compile, so a retry would compile the same thing
                    }

                    continue;
                }

                var withEdges = await WithCsprojEdgesAsync(plan.Changes, committed, edges, cancellationToken);
                if (BetweenEdgeGateAndApply is { } seam)
                {
                    await seam(cancellationToken);
                }

                ApplyOutcome applied;
                try
                {
                    applied = await ApplyMoveAsync(plan, withEdges, dryRun, committed, cancellationToken);
                }
                catch (PartialWriteException)
                {
                    // Never retried: a second attempt can end in a refusal saying nothing was moved, which would hide the files already changed.
                    if (attempt == 2 && !await CommittedIsAsync(committed, cancellationToken))
                    {
                        facts.Add(workspaceChanged);
                    }

                    throw;
                }
                catch (Exception ex) when (ex is IWriteFailure)
                {
                    last = (IWriteFailure)ex;

                    // A refusal because the workspace moved (the helper recompiled without the edges, or the chokepoint's foreign-write re-validation fired) is a window miss; anything else stands.
                    if (last.ErrorCode != FailureCode.ConcurrentEditRefused && await CommittedIsAsync(committed, cancellationToken))
                    {
                        throw;
                    }

                    continue;
                }

                foreach (var edge in edges)
                {
                    var what = edge.Kind == ProjectEdgeKind.ProjectReference ? $"a ProjectReference to '{edge.ToProject}'" : $"InternalsVisibleTo '{edge.ToProject}'";
                    facts.Add(new MoveFact(MoveFactKind.CsprojEdgeAdded, $"{edge.FromProject} -> {edge.ToProject}", $"{(dryRun ? "would add" : "added")} {what} to the project file of '{edge.FromProject}'."));
                }

                if (applied.ReloadPending)
                {
                    facts.Add(new MoveFact(MoveFactKind.ReloadPending, string.Join(", ", edges.Select(e => e.FromProject).Distinct()), "the project file was written; a background reload of the workspace follows, and the next call waits for it."));
                }

                return applied;
            }

            facts.Add(workspaceChanged);
            throw (Exception)last!;
        }
        finally
        {
            holder?.Dispose();
        }
    }

    /// <summary>
    /// Fraction of <paramref name="oldContent"/>'s line count that <paramref name="newContent"/>
    /// would remove. Only shrinkage counts -> a large *increase* (codegen, genuine expansion) is
    /// not the "submitted a fragment as if it were the whole file" failure mode this guards
    /// against, so it's exempt. Returns 0 for a new file (no oldContent to shrink from) or a
    /// same-size-or-larger replacement.
    /// </summary>
    private static double PercentLinesRemoved(string? oldContent, string newContent)
    {
        if (string.IsNullOrEmpty(oldContent))
        {
            return 0;
        }

        int oldLines = oldContent.Split('\n').Length;
        int newLines = newContent.Split('\n').Length;
        if (newLines >= oldLines || oldLines == 0)
        {
            return 0;
        }

        return (oldLines - newLines) / (double)oldLines;
    }

    /// <summary>
    /// Count of non-blank source lines in <paramref name="content"/> that contain real C# syntax
    /// (tokens), as opposed to lines that are blank or entirely comment trivia. Parsed rather than
    /// regex-matched so that comment markers appearing inside string literals don't skew the count.
    /// Returns 0 (guard exempt -> see <see cref="PercentActiveCodeLinesRemoved"/>) if the content
    /// doesn't parse as C#, since a non-.cs file has no meaningful "active code line" notion here.
    /// </summary>
    private static int CountActiveCodeLines(string content)
    {
        var tree = CSharpSyntaxTree.ParseText(content);
        var text = tree.GetText();
        var activeLines = new HashSet<int>();
        foreach (var token in tree.GetRoot().DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.None) || token.IsKind(SyntaxKind.EndOfFileToken))
            {
                continue;
            }

            int startLine = text.Lines.GetLineFromPosition(token.SpanStart).LineNumber;
            int endLine = text.Lines.GetLineFromPosition(token.Span.End).LineNumber;
            for (int line = startLine; line <= endLine; line++)
            {
                activeLines.Add(line);
            }
        }

        return activeLines.Count;
    }

    /// <summary>
    /// Fraction of <paramref name="oldContent"/>'s active (non-comment, non-blank) C# code lines
    /// that <paramref name="newContent"/> would remove. This catches the case the raw
    /// <see cref="PercentLinesRemoved"/> line-count guard misses entirely: an agent that comments
    /// out every existing line one-for-one (e.g. prefixing each with "// ") produces a file with
    /// the SAME line count as before, so the shrink guard sees 0% change, even though the file now
    /// contains no working code. Only files that still look like C# after the edit are checked
    /// (both old and new content must parse to at least one active line) -> a genuine full-file
    /// deletion-to-near-empty is already caught by the line-count guard, and non-.cs content has no
    /// "active code line" concept to compare. Returns 0 (exempt) for a new file or malformed content.
    /// </summary>
    private static double PercentActiveCodeLinesRemoved(string filePath, string? oldContent, string newContent)
    {
        if (string.IsNullOrEmpty(oldContent) || !filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        int oldActive = CountActiveCodeLines(oldContent);
        if (oldActive == 0)
        {
            return 0;
        }

        int newActive = CountActiveCodeLines(newContent);
        if (newActive >= oldActive)
        {
            return 0;
        }

        return (oldActive - newActive) / (double)oldActive;
    }

    /// <summary>
    /// Builds the success-response payload for a diff-hunk apply (ApplyDiffTool's changesetFormat=diff
    /// branch, and ApplyUnifiedDiffTool), including <paramref name="diffReport"/>'s findings when it has
    /// any. Previously a hunk whose header line counts didn't match its own body (e.g. declaring 2
    /// removed/10 added lines when the body actually had 2 removed/159 added) was only logged
    /// server-side on success -> the caller had no way to learn its hunk was malformed until the file
    /// came out wrong. Surfacing it here lets the calling model catch its own mistake immediately.
    /// </summary>
    private static object BuildDiffApplyResponseData(
        ApplyChangesResult strippedResult,
        DiffHunkAnalyzer.DiffReport diffReport,
        bool returnDiff,
        Dictionary<FilePathWrapper, string> diffChanges,
        IReadOnlyDictionary<string, string?>? preImages)
    {
        if (!returnDiff && !diffReport.HasFindings)
        {
            return strippedResult;
        }

        return new DiffApplyResponse(
            strippedResult,
            returnDiff ? ValidateAndApplyHelper.BuildDiffFromPreImages(diffChanges, preImages) : null,
            diffReport.HasFindings ? diffReport.Describe() : null);
    }

    // The apply result beside its diff. It forwards the result's facts, and those of its findings, which are otherwise
    // out of the renderer's sight one level down.
    private sealed record DiffApplyResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("result")] ApplyChangesResult Result,
        [property: System.Text.Json.Serialization.JsonPropertyName("diff")] object? Diff,
        [property: System.Text.Json.Serialization.JsonPropertyName("diffHunkFindings"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] object? DiffHunkFindings) : RoslynSentinel.Common.EngineHints.IHasFacts
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts =>
            [.. Result.Facts, .. (Result.OtherData ?? []).Select(item => item.Fact).OfType<RoslynSentinel.Common.EngineHints.IEngineHint>()];
    }

    // The diff writers' checks on the file's text before and after the hunks (see TypeDeclarationEditGuard).
    // Throws when the hunks would leave no type; otherwise returns the warnings for the result. A removal above
    // LargeShrinkRejectionThreshold is reported as a Caution: the diff writers apply it, unlike a files-format apply.
    private IReadOnlyList<OtherDataItem> CheckDiffTypeDeclarations(string toolName, FilePathWrapper filePath, string before, string after)
    {
        var path = WorkspaceFileEditService.DisplayPath(filePath);
        if (TypeDeclarationEditGuard.NoTypeLeft(path, before, after, batch: false, toolName) is { } noTypeLeft)
        {
            throw noTypeLeft;
        }

        var findings = new List<OtherDataItem>();
        if (TypeDeclarationEditGuard.DescribeMovedToGlobalNamespace(path, before, after) is { } movedToGlobal)
        {
            findings.Add(movedToGlobal);
        }

        var linesRemoved = PercentLinesRemoved(before, after);
        var activeRemoved = PercentActiveCodeLinesRemoved(filePath, before, after);
        var removed = Math.Max(linesRemoved, activeRemoved);
        if (removed > LargeShrinkRejectionThreshold)
        {
            // SIGNAL-GAP: the removed percent is message text only; OtherDataItem has no numeric field.
            var measured = activeRemoved > linesRemoved ? "active code lines" : "lines";
            findings.Add(new OtherDataItem(OtherDataItem.Sources.LargeRemoval, $"{path}: this diff removes {removed:P0} of the file's {measured}.", FindingSeverity.Caution));
        }

        return findings;
    }

    // action=validate: ValidateDiffAsync returns diagnostics only, so the hunks are applied in memory here to run the checks apply runs.
    // A missing document or a diff that does not apply is left to ValidateDiffAsync to report.
    private async Task<IReadOnlyList<OtherDataItem>> CheckDiffTypeDeclarationsAsync(string toolName, FilePathWrapper filePath, string unifiedDiff, CancellationToken cancellationToken)
    {
        var lookup = await _workspaceManager.GetDocumentAsync(filePath, ReadSource.Committed, cancellationToken);
        if (!lookup.TryGetDocument(out var document))
        {
            return [];
        }

        var oldText = await document.GetTextAsync(cancellationToken: cancellationToken);
        try
        {
            return CheckDiffTypeDeclarations(toolName, filePath, oldText.ToString(), _diffEngine.ApplyDiff(oldText, unifiedDiff, out _).ToString());
        }
        catch (DiffApplyException)
        {
            return [];
        }
    }

    /// <summary>
    /// A files-format apply where any file would lose more than this fraction of its line count
    /// (see <see cref="PercentLinesRemoved"/>), or of its active C# code lines (see
    /// <see cref="PercentActiveCodeLinesRemoved"/>), is rejected (see
    /// <see cref="FailureCode.ConfirmationRequired"/>) rather than applied -> the first check
    /// catches a caller submitting only a changed fragment as if it were the entire file; the
    /// second catches the same intent expressed by commenting out the whole file instead of
    /// shortening it, which leaves the raw line count unchanged. A large increase in either
    /// dimension is exempt from both. The diff writers use the same measures and threshold but only report a Caution.
    /// </summary>
    private const double LargeShrinkRejectionThreshold = 0.5;
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: changesetFormat=files requires 'changes' (filePath/unifiedDiff
    // unused); changesetFormat=diff requires 'filePath' and 'unifiedDiff' (changes unused). No single
    // param is universally required beyond changesetFormat/action, so a model can supply the wrong
    // subset for its chosen format and only find out at runtime.
    public async Task<object> ApplyDiffTool(
        ToolCallReason reason,
        ChangesetFormat changesetFormat,
        ProposedChangeAction action,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=files, unused otherwise.
        Dictionary<string, string>? changes = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=diff, unused otherwise.
        string? filePath = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=diff, unused otherwise.
        string? unifiedDiff = null,
        int retryCount = 3,
        bool validateOnApply = true,
        bool returnDiff = false,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        if (changesetFormat == ChangesetFormat.files)
        {
            if (changes == null)
            {
                throw new InvalidArgumentException("changes is required when changesetFormat=files.");
            }

            // MCP wire type is Dictionary<string,string>: a Dictionary<FilePathWrapper,...> tool
            // parameter makes System.Text.Json.Schema.JsonSchemaExporter fall back to an
            // unrepresentable `true` schema node for the key type, which LM Studio's grammar
            // converter rejects outright ("Unrecognized schema: true"). Resolve keys to
            // FilePathWrapper here instead, after the schema boundary.
            Dictionary<FilePathWrapper, string> resolvedChanges = changes.ToDictionary(
                kvp => _workspaceManager.ResolveFromWire(kvp.Key),
                kvp => kvp.Value);

            if (action == ProposedChangeAction.apply)
            {
                string? oversizedFile = null;
                double oversizedPercent = 0;
                bool oversizedIsCommentCollapse = false;
                foreach (var (changedPath, newContent) in resolvedChanges)
                {
                    var oldContent = await ExistingTextReader.ReadAsync(_workspaceManager, changedPath, cancellationToken);
                    var percentRemoved = PercentLinesRemoved(oldContent, newContent);
                    var percentActiveRemoved = PercentActiveCodeLinesRemoved(changedPath, oldContent, newContent);
                    if (percentRemoved > LargeShrinkRejectionThreshold || percentActiveRemoved > LargeShrinkRejectionThreshold)
                    {
                        oversizedFile = changedPath;
                        oversizedPercent = Math.Max(percentRemoved, percentActiveRemoved);
                        oversizedIsCommentCollapse = percentActiveRemoved > LargeShrinkRejectionThreshold && percentRemoved <= LargeShrinkRejectionThreshold;
                        break;
                    }
                }

                if (oversizedFile != null)
                {
                    throw new EditRefusedException(FailureCode.ConfirmationRequired,
                        oversizedIsCommentCollapse
                            ? $"File '{oversizedFile}' would have {oversizedPercent:P0} of its active code lines turned into comments, exceeding the {LargeShrinkRejectionThreshold:P0} threshold for a files-format apply. " +
                              "This usually means the intended change (or a partial rewrite) was commented out instead of actually being edited or removed, rather than a genuine intentional deletion. If this is a genuine intentional removal of this code, re-submit ApplyDiff with the complete file content included in 'changes'. For a partial edit, use changesetFormat=diff instead."
                            : $"File '{oversizedFile}' would shrink by {oversizedPercent:P0}, exceeding the {LargeShrinkRejectionThreshold:P0} threshold for a files-format apply. " +
                              "This usually means only a changed fragment was submitted instead of the complete file content. If this is a genuine whole-file rewrite, re-submit ApplyDiff with the complete file content included in 'changes'. For a partial edit, use changesetFormat=diff instead.");
                }

                // Normalize each file's content to the policy EOL (resolver).
                var normalizedChanges = new DocumentChangeSet();
                foreach (var (changeTargetPath, newContent) in resolvedChanges)
                {
                    var existingText = await ExistingTextReader.ReadAsync(_workspaceManager, changeTargetPath, cancellationToken);
                    var normalizedContent = newContent;
                    if (!string.IsNullOrEmpty(existingText))
                    {
                        var targetEol = _workspaceManager.ResolveEol((string)changeTargetPath, existingText);
                        normalizedContent = EolUtilities.NormalizeEol(newContent, targetEol);
                    }
                    normalizedChanges[changeTargetPath] = normalizedContent;
                }

                ApplyChangesResult result;
                IReadOnlyList<OtherDataItem>? nearMissFindings = null;
                try
                {
                    result = await _workspaceManager.ApplyProposedChangesAsync(normalizedChanges, retryCount, validateChanges: validateOnApply, rollbackOnPartialFailure: true, operationLabel: "ApplyDiff", staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale, reportCompileErrors: !validateOnApply);
                }
                catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
                {
                    var report = ex.Failure.Diagnostics;
                    var nearMissFix = await NearMissAutoCorrector.TryAutoCorrectAsync(_workspaceManager, normalizedChanges, report, "ApplyDiff", StaleReadPolicy.RefuseIfObservedStale, cancellationToken);
                    if (nearMissFix?.ApplyResult is not { } correctedResult)
                    {
                        var rejection = await EditImpactGate.RejectionAsync(_workspaceManager, normalizedChanges, report, "ApplyDiff: the diff was valid and matched the target file, but the resulting code introduces new compiler errors - change not applied. Fix the issue(s) below and retry:\n",
                            renamedAway => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, editedFilePaths: normalizedChanges.Keys.Select(k => (string)k).ToList(), renamedAwayNames: renamedAway),
                            cancellationToken);
                        throw WriteRefusal.ToException(rejection with { OtherData = nearMissFix?.RefusalNotes, Facts = [.. rejection.Facts, .. CompileRefusalRetry.FactsFor(ex)] });
                    }

                    result = correctedResult;
                    normalizedChanges = new DocumentChangeSet(nearMissFix.CorrectedChanges);
                    nearMissFindings = nearMissFix.Findings;
                }
                var changeId = Guid.NewGuid().ToString("n")[..8];
                var blobWrite = await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "apply_diff", result, blobChangeId: changeId);
                // PreImages (full pre-edit file content) is dropped from the default response -
                // it's already captured in the undo blob written above (GetOperationDetailTool/
                // UndoChangeTool can retrieve it) and was the single largest contributor to
                // ApplyDiffTool responses exceeding the calling harness's token limit on large files.
                var strippedResult = result with { PreImages = null, ChangeId = blobWrite.Written ? changeId : null, OtherData = OtherDataItem.Merge(result.OtherData, nearMissFindings) };
                object responseData = returnDiff
                    ? new DiffApplyResponse(strippedResult, ValidateAndApplyHelper.BuildDiffFromPreImages(resolvedChanges, result.PreImages), null)
                    : strippedResult;
                return responseData;
            }

            if (action == ProposedChangeAction.validate)
            {
                // Normalize each file's content to the policy EOL (resolver) before validation.
                var normalizedValidateChanges = new DocumentChangeSet();
                foreach (var (valPath, valContent) in resolvedChanges)
                {
                    var existingText = await ExistingTextReader.ReadAsync(_workspaceManager, valPath, cancellationToken);
                    var normalizedContent = valContent;
                    if (!string.IsNullOrEmpty(existingText))
                    {
                        var targetEol = _workspaceManager.ResolveEol((string)valPath, existingText);
                        normalizedContent = EolUtilities.NormalizeEol(valContent, targetEol);
                    }
                    normalizedValidateChanges[valPath] = normalizedContent;
                }

                var validationResult = await _validationEngine.ValidateChangesAsync(normalizedValidateChanges, cancellationToken: cancellationToken);
                var committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var uncheckedFindings = UncheckedPathFindings.BuildUncheckedFindings(committed, normalizedValidateChanges.Keys).ToList();
                if (validationResult.IsError)
                {
                    throw new EditRefusedException(FailureCode.ValidationFailed, $"ApplyDiff validate failed: {validationResult.Diagnostics}")
                    {
                        StructuredDetail = uncheckedFindings.Count > 0 ? uncheckedFindings.Cast<object>().ToList() : null
                    };
                }

                return validationResult with { OtherData = OtherDataItem.Merge(validationResult.OtherData, uncheckedFindings) };
            }
        }
        else if (changesetFormat == ChangesetFormat.diff)
        {
            if (filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded)
            {
                throw new SolutionNotLoadedException(SolutionNotLoadedMessage.ForFilePath("ApplyDiff", _workspaceManager.LoadState)) { Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState) };
            }

            if (!filePathResolved.Validated && string.IsNullOrWhiteSpace(filePath) && string.IsNullOrEmpty(unifiedDiff))
            {
                throw new InvalidArgumentException("ApplyDiff: both 'filePath' and 'unifiedDiff' are required when changesetFormat=diff.");
            }

            if (!filePathResolved.Validated)
            {
                throw new InvalidArgumentException(string.IsNullOrWhiteSpace(filePath) ? "ApplyDiff: 'filePath' is required when changesetFormat=diff (it names the single file the unifiedDiff applies to). Only changesetFormat=files takes multiple files via 'changes'." : $"ApplyDiff: 'filePath' ('{filePath}') could not be resolved: the loaded solution has no root directory to resolve a relative path against. Pass an absolute path.");
            }

            if (string.IsNullOrEmpty(unifiedDiff))
            {
                throw new InvalidArgumentException("ApplyDiff: 'unifiedDiff' is required when changesetFormat=diff.");
            }

            if (action == ProposedChangeAction.apply)
            {
                // One lookup, owned by the read chokepoint: case-insensitive exact path, then a unique
                // bare name; a miss names the closest real paths (or the ambiguous candidates).
                var lookup = await _workspaceManager.GetDocumentAsync(filePathResolved, ReadSource.Committed, cancellationToken);
                if (!lookup.TryGetDocument(out var document))
                {
                    throw LookupMiss(lookup);
                }

                var oldText = await document.GetTextAsync(cancellationToken: cancellationToken);
                var newContent = _diffEngine.ApplyDiff(oldText, unifiedDiff, out var diffReport).ToString();
                var targetPath = document.FilePath ?? filePathResolved;
                var diffChanges = new DocumentChangeSet
                {
                    [targetPath] = newContent
                };
                var namespaceFindings = CheckDiffTypeDeclarations("ApplyDiff", filePathResolved, oldText.ToString(), newContent);
                ApplyChangesResult result;
                IReadOnlyList<OtherDataItem>? nearMissFindings = null;
                try
                {
                    result = await _workspaceManager.ApplyProposedChangesAsync(diffChanges, validateChanges: validateOnApply, operationLabel: "ApplyDiff", staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale, reportCompileErrors: !validateOnApply);
                }
                catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
                {
                    var report = ex.Failure.Diagnostics;
                    var nearMissFix = await NearMissAutoCorrector.TryAutoCorrectAsync(_workspaceManager, diffChanges, report, "ApplyDiff", StaleReadPolicy.RefuseIfObservedStale, cancellationToken);
                    if (nearMissFix?.ApplyResult is not { } correctedResult)
                    {
                        var rejection = await EditImpactGate.RejectionAsync(_workspaceManager, diffChanges, report, "ApplyDiff: the diff was valid and matched the target file, but the resulting code introduces new compiler errors - change not applied. Fix the issue(s) below and retry:\n",
                            renamedAway => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, editedFilePaths: diffChanges.Keys.Select(k => (string)k).ToList(), renamedAwayNames: renamedAway),
                            cancellationToken);
                        throw WriteRefusal.ToException(rejection with { OtherData = nearMissFix?.RefusalNotes, Facts = [.. rejection.Facts, .. CompileRefusalRetry.FactsFor(ex)] });
                    }

                    result = correctedResult;
                    diffChanges = new DocumentChangeSet(nearMissFix.CorrectedChanges);
                    nearMissFindings = nearMissFix.Findings;
                }

                var changeId = Guid.NewGuid().ToString("n")[..8];
                var blobWrite = await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "apply_diff", result, blobChangeId: changeId);
                var strippedDiffResult = result with { PreImages = null, ChangeId = blobWrite.Written ? changeId : null, OtherData = OtherDataItem.Merge(result.OtherData, [.. nearMissFindings ?? [], .. namespaceFindings]) };
                object diffResponseData = BuildDiffApplyResponseData(strippedDiffResult, diffReport, returnDiff, diffChanges, result.PreImages);
                return diffResponseData;
            }

            if (action == ProposedChangeAction.validate)
            {
                var namespaceFindings = await CheckDiffTypeDeclarationsAsync("ApplyDiff", filePathResolved, unifiedDiff, cancellationToken);
                var validationResult = await _validationEngine.ValidateDiffAsync(filePathResolved.Absolute, unifiedDiff, cancellationToken: cancellationToken);
                if (validationResult.IsError)
                {
                    throw new EditRefusedException(FailureCode.ValidationFailed, $"ApplyDiff diff validate failed: {validationResult.Diagnostics.ToInfo()}");
                }

                return validationResult with { OtherData = OtherDataItem.Merge(validationResult.OtherData, namespaceFindings) };
            }
        }

        throw new System.Diagnostics.UnreachableException($"Unhandled changesetFormat '{changesetFormat}' / action '{action}'.");
    }
    // Simplified, diff-only sibling of ApplyDiffTool -> collapses ApplyDiffTool's two required-param-sets
    // (files: 'changes' dict / diff: 'filePath'+'unifiedDiff', with 'filePath' silently ignored in
    // files mode) into a single always-required (filePath, unifiedDiff) pair, closing the common
    // agent footgun of supplying unifiedDiff without filePath. Whole-file rewrites now go through
    // WriteFileTool(operation=ReplaceFile) instead of a 'files' mode here. ApplyDiffTool itself is kept
    // unchanged (not deleted) so its multi-file 'files' mode can be reactivated later if needed.
    // Moved here (off the default MCP surface, this class carries no [McpServerToolType]) from
    // WorkspaceTools.cs -> ReplaceSnippetTool there now covers small exact-text edits on the
    // default surface without diff-hunk syntax; this tool is kept for reactivation if a genuine
    // need for multi-line diff-hunk edits resurfaces. See
    // docs/current/design_applyunifieddiff_replace_snippet_v1.md.
    public async Task<object> ApplyUnifiedDiffTool(
    ToolCallReason reason,
    ProposedChangeAction action,
    string filePath,
    string unifiedDiff,
    bool validateOnApply = true,
    bool returnDiff = false,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        if (filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded)
        {
            throw new SolutionNotLoadedException(SolutionNotLoadedMessage.ForFilePath("ApplyUnifiedDiff", _workspaceManager.LoadState)) { Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState) };
        }

        if (!filePathResolved.Validated)
        {
            throw new InvalidArgumentException(string.IsNullOrWhiteSpace(filePath) ? "ApplyUnifiedDiff: 'filePath' is required (it names the single file the unifiedDiff applies to)." : $"ApplyUnifiedDiff: 'filePath' ('{filePath}') could not be resolved: the loaded solution has no root directory to resolve a relative path against. Pass an absolute path.");
        }

        if (string.IsNullOrEmpty(unifiedDiff))
        {
            throw new InvalidArgumentException("ApplyUnifiedDiff: 'unifiedDiff' is required.");
        }

        if (action == ProposedChangeAction.apply)
        {
            // One lookup, owned by the read chokepoint: case-insensitive exact path, then a unique
            // bare name; a miss names the closest real paths (or the ambiguous candidates).
            var lookup = await _workspaceManager.GetDocumentAsync(filePathResolved, ReadSource.Committed, cancellationToken);
            if (!lookup.TryGetDocument(out var document))
            {
                throw LookupMiss(lookup);
            }

            var oldText = await document.GetTextAsync(cancellationToken: cancellationToken);
            var newContent = _diffEngine.ApplyDiff(oldText, unifiedDiff, out var diffReport).ToString();
            var targetPath = document.FilePath ?? filePathResolved;
            var diffChanges = new DocumentChangeSet
            {
                [targetPath] = newContent
            };
            var namespaceFindings = CheckDiffTypeDeclarations("ApplyUnifiedDiff", filePathResolved, oldText.ToString(), newContent);
            ApplyChangesResult result;
            IReadOnlyList<OtherDataItem>? nearMissFindings = null;
            try
            {
                result = await _workspaceManager.ApplyProposedChangesAsync(diffChanges, validateChanges: validateOnApply, operationLabel: "ApplyUnifiedDiff", staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale, reportCompileErrors: !validateOnApply);
            }
            catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)
            {
                var report = ex.Failure.Diagnostics;
                var nearMissFix = await NearMissAutoCorrector.TryAutoCorrectAsync(_workspaceManager, diffChanges, report, "ApplyUnifiedDiff", StaleReadPolicy.RefuseIfObservedStale, cancellationToken);
                if (nearMissFix?.ApplyResult is not { } correctedResult)
                {
                    var rejection = await EditImpactGate.RejectionAsync(_workspaceManager, diffChanges, report, "ApplyUnifiedDiff: the diff was valid and matched the target file, but the resulting code introduces new compiler errors - change not applied. Fix the issue(s) below and retry:\n",
                        renamedAway => CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, cancellationToken, editedFilePaths: diffChanges.Keys.Select(k => (string)k).ToList(), renamedAwayNames: renamedAway),
                        cancellationToken);
                    throw WriteRefusal.ToException(rejection with { OtherData = nearMissFix?.RefusalNotes, Facts = [.. rejection.Facts, .. CompileRefusalRetry.FactsFor(ex)] });
                }

                result = correctedResult;
                diffChanges = new DocumentChangeSet(nearMissFix.CorrectedChanges);
                nearMissFindings = nearMissFix.Findings;
            }

            var changeId = Guid.NewGuid().ToString("n")[..8];
            var blobWrite = await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "apply_unified_diff", result, blobChangeId: changeId);
            var strippedDiffResult = result with { PreImages = null, ChangeId = blobWrite.Written ? changeId : null, OtherData = OtherDataItem.Merge(result.OtherData, [.. nearMissFindings ?? [], .. namespaceFindings]) };
            object diffResponseData = BuildDiffApplyResponseData(strippedDiffResult, diffReport, returnDiff, diffChanges, result.PreImages);
            return diffResponseData;
        }

        if (action == ProposedChangeAction.validate)
        {
            var namespaceFindings = await CheckDiffTypeDeclarationsAsync("ApplyUnifiedDiff", filePathResolved, unifiedDiff, cancellationToken);
            var validationResult = await _validationEngine.ValidateDiffAsync(filePathResolved.Absolute, unifiedDiff, cancellationToken: cancellationToken);
            if (validationResult.IsError)
            {
                throw new EditRefusedException(FailureCode.ValidationFailed, $"ApplyUnifiedDiff validate failed.") { StructuredDetail = validationResult.Diagnostics };
            }

            return validationResult with { OtherData = OtherDataItem.Merge(validationResult.OtherData, namespaceFindings) };
        }

        throw new System.Diagnostics.UnreachableException($"Unhandled action '{action}'.");
    }

    // A failed document lookup as the exception to throw: the lookup's own text and facts.
    internal static SentinelException LookupMiss(DocumentLookupResult lookup)
    {
        var text = lookup.DescribeWithFacts();
        return lookup.Status == DocumentLookupStatus.Ambiguous
            ? new AmbiguousTargetException(text.Message) { Facts = text.Facts }
            : new NotFoundException(text.Message, MissingTargetKinds.File, lookup.RequestedPath) { Facts = text.Facts };
    }
}
