using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits modifiers.</summary>
public class ModifierEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ModifierEditEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Batch form of <see cref="AddModifierAsync"/>/<see cref="RemoveModifierAsync"/>: applies every
    /// edit in <paramref name="edits"/> to <paramref name="filePath"/> against ONE original syntax root,
    /// then folds all replacements into a single <see cref="RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync"/>
    /// call. Calling the single-edit methods N times independently would be wrong for a multi-edit batch
    /// targeting the same file: each call resolves against its own fresh GetCurrentSolutionAsync root, so
    /// the second call's UpdatedText would silently discard the first edit instead of compounding it.
    /// Returns one <see cref="DocumentEditResult"/> for the whole file: <see cref="EditOutcome.Modified"/>
    /// with UpdatedText on full success, or a non-Modified outcome with every per-index
    /// failure joined into Message (never a partial write) when any edit in this file's group fails to
    /// resolve, or two edits collide on the same target node.
    /// </summary>
    public async Task<DocumentEditResult> ApplyModifierBatchAsync(FilePathWrapper filePath, IReadOnlyList<ModifierBatchItem> edits, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var failures = new List<BatchEditFailure>();
        var resolvedTargets = new Dictionary<int, MemberDeclarationSyntax>();
        foreach (var edit in edits)
        {
            try
            {
                var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, edit.TargetName, cancellationToken)
                    .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList();
                var target = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;
                if (target == null)
                {
                    var detail = MemberRefactoringNotFound.BatchDetail(edit.Index, edit.TargetName, "declaration", "targetName", MemberRefactoringNotFound.MemberNames(root), filePath.ToString());
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.NotFound, detail.Message) { Facts = detail.Facts });
                    continue;
                }
                resolvedTargets[edit.Index] = target;
            }
            catch (SentinelException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}") { Facts = ex.Facts });
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        // Same-node collision check: two edits resolving to the identical declaration is the node-identity
        // equivalent of ReplaceSnippet batch's span-overlap rejection -> reject before building any replacement.
        var seen = new Dictionary<MemberDeclarationSyntax, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TargetName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, FailureCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] both resolve to the same target in '{filePath}'. Split these into separate calls."));
            }
            else
            {
                seen[kvp.Value] = kvp.Key;
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var replacements = new Dictionary<SyntaxNode, SyntaxNode>();
        foreach (var edit in edits)
        {
            var target = resolvedTargets[edit.Index];
            var kind = SyntaxFacts.GetKeywordKind(edit.Modifier);
            if (kind == SyntaxKind.None)
            {
                kind = SyntaxFacts.GetContextualKeywordKind(edit.Modifier);
            }

            if (edit.Action == AddRemoveAction.add)
            {
                if (target.Modifiers.Any(m => m.IsKind(kind)))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): modifier already exists."));
                    continue;
                }
                var token = SyntaxFactory.Token(kind).WithTrailingTrivia(SyntaxFactory.Space);
                replacements[target] = target.WithModifiers(target.Modifiers.Add(token));
            }
            else
            {
                if (!target.Modifiers.Any(m => m.IsKind(kind)))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): modifier not found."));
                    continue;
                }
                replacements[target] = target.WithModifiers(SyntaxFactory.TokenList(target.Modifiers.Where(m => !m.IsKind(kind))));
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var replaced = await RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync(document, root, replacements, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        if (!replaced.AllReplacementsApplied)
        {
            // A replacement whose target could not be located in the evolving tree used to be skipped silently, so the
            // tool reported success for an edit that was never written. Name each affected edit and refuse to write.
            var unlocated = edits
                .Where(e => resolvedTargets.TryGetValue(e.Index, out var node) && replaced.UnlocatedNodes.Contains(node))
                .Select(e => new BatchEditFailure(e.Index, e.TargetName, FailureCode.InvalidArgument, $"batchEdits[{e.Index}] ({e.TargetName}): the target could not be located after other edits in this batch changed the tree (it is nested inside, or overlaps, another edit's target in '{filePath}'). Split these edits into separate calls."))
                .ToList();
            if (unlocated.Count == 0)
            {
                unlocated.Add(new BatchEditFailure(-1, filePath.ToString(), FailureCode.InvalidArgument, $"'{filePath}': {replaced.UnlocatedNodes.Count} edit(s) could not be applied because their targets could not be located. Split these edits into separate calls."));
            }
            throw new BatchEditException(string.Join("\n", unlocated.Select(f => f.Message)), unlocated);
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = replaced.Text
        };
    }

    public async Task<DocumentEditResult> AddModifierAsync(FilePathWrapper filePath, string targetName, string modifier, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        MemberDeclarationSyntax? target = null;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList();
        target = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (target == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        var kind = SyntaxFacts.GetKeywordKind(modifier);
        if (kind == SyntaxKind.None)
        {
            kind = SyntaxFacts.GetContextualKeywordKind(modifier);
        }

        if (target.Modifiers.Any(m => m.IsKind(kind)))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "// Cannot edit: modifier already exists.",
                UpdatedText = root.ToFullString()
            };
        }

        var token = SyntaxFactory.Token(kind).WithTrailingTrivia(SyntaxFactory.Space);
        var newModifiers = target.Modifiers.Add(token);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, target.WithModifiers(newModifiers), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> RemoveModifierAsync(FilePathWrapper filePath, string targetName, string modifier, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        MemberDeclarationSyntax? target = null;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList();
        target = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (target == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        var kind = SyntaxFacts.GetKeywordKind(modifier);
        if (kind == SyntaxKind.None)
        {
            kind = SyntaxFacts.GetContextualKeywordKind(modifier);
        }

        if (!target.Modifiers.Any(m => m.IsKind(kind)))
        {
            var miss = MemberRefactoringNotFound.ModifierMessage(modifier, targetName, target);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = miss.Message,
                Facts = miss.Facts,
                UpdatedText = root.ToFullString()
            };
        }

        var newModifiers = SyntaxFactory.TokenList(target.Modifiers.Where(m => !m.IsKind(kind)));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, target.WithModifiers(newModifiers), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }
}
