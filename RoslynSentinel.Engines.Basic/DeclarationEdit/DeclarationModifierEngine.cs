using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

public class DeclarationModifierEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;

    public DeclarationModifierEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine)
    {
        _workspaceManager = workspaceManager;
        _symbolNavigationEngine = symbolNavigationEngine;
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

    /// <summary>
    /// Batch form of <see cref="AddAttributeAsync"/>/<see cref="ReplaceAttributeAsync"/>/
    /// <see cref="RemoveAttributeAsync"/>: same execution model as <see cref="ApplyModifierBatchAsync"/> ->
    /// resolve every edit's target against ONE original root, reject same-node collisions, fold all
    /// replacements into one <see cref="RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync"/> call.
    /// </summary>
    public async Task<AttributeRemovalResult> ApplyAttributeBatchAsync(FilePathWrapper filePath, IReadOnlyList<AttributeBatchItem> edits, CancellationToken cancellationToken = default)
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
        var resolvedTargets = new Dictionary<int, SyntaxNode>();
        foreach (var edit in edits)
        {
            try
            {
                var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, edit.TargetName, cancellationToken);
                var typeCandidates = allCandidates
                    .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                    .ToList();
                var memberCandidates = SyntaxTargetResolver.IncludeOwnTypeBesideConstructors(
                    allCandidates.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList(),
                    typeCandidates);
                var memberTarget = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node;
                SyntaxNode? targetNode = memberTarget;
                targetNode ??= SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node;

                if (targetNode == null)
                {
                    var detail = MemberRefactoringNotFound.BatchDetail(edit.Index, edit.TargetName, "declaration", "targetName", MemberRefactoringNotFound.MemberNames(root), filePath.ToString());
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.NotFound, detail.Message) { Facts = detail.Facts });
                    continue;
                }
                resolvedTargets[edit.Index] = targetNode;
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

        // Same-node collision: two edits on the identical declaration. A type and a member inside it are NOT a collision
        // any more - text-span edits compose across ancestor/descendant targets.
        var seen = new Dictionary<SyntaxNode, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TargetName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, FailureCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] resolve to the same target in '{filePath}'. Split these into separate calls."));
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

        var eol = _workspaceManager.ResolveEol(filePath.ToString(), sourceText.ToString());
        var textEdits = new List<AttributeTextEditBuilder.TextEdit>();
        var appliedIndexes = new List<int>();
        var removedAttributes = new List<RemovedAttribute>();
        foreach (var edit in edits)
        {
            var targetNode = resolvedTargets[edit.Index];

            if (edit.Action == AttributeModifyAction.add)
            {
                var addLists = AttributeTextEditBuilder.ParseAttributeLists(edit.ExistingAttribute);
                if (addLists.Count == 0)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): invalid attribute source."));
                    continue;
                }
                try
                {
                    var addEdits = AttributeTextEditBuilder.BuildAddEdits(edit.Index, targetNode, addLists, sourceText, eol);
                    if (addEdits.Count > 0)
                    {
                        textEdits.AddRange(addEdits);
                        appliedIndexes.Add(edit.Index);
                    }
                }
                catch (InvalidArgumentException ex)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}") { Facts = ex.Facts });
                    continue;
                }
            }
            else if (edit.Action == AttributeModifyAction.replace)
            {
                if (string.IsNullOrEmpty(edit.NewAttribute))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): newAttribute is required for action 'replace'."));
                    continue;
                }
                var newAttributes = AttributeTextEditBuilder.ParseAttributeLists(edit.NewAttribute).SelectMany(l => l.Attributes).ToList();
                if (newAttributes.Count == 0)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): invalid new attribute source."));
                    continue;
                }
                var matches = MatchExistingAttributes(targetNode, edit.ExistingAttribute);
                if (matches.Count > 1)
                {
                    var ambiguous = BuildAmbiguousAttributeMatch(filePath.ToString(), edit.TargetName, edit.ExistingAttribute, sourceText, matches);
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ambiguous.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ambiguous.Message}") { Facts = ambiguous.Facts });
                    continue;
                }

                if (matches is not [var oldAttr])
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): attribute '{edit.ExistingAttribute}' not found on target."));
                    continue;
                }
                try
                {
                    textEdits.Add(AttributeTextEditBuilder.BuildReplaceEdit(edit.Index, oldAttr, newAttributes, eol));
                }
                catch (InvalidArgumentException ex)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}") { Facts = ex.Facts });
                    continue;
                }

                appliedIndexes.Add(edit.Index);
            }
            else
            {
                if (targetNode is not MemberDeclarationSyntax memberTarget2)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): action 'remove' requires a declaration target."));
                    continue;
                }
                var removing = MatchExistingAttributes(memberTarget2, edit.ExistingAttribute);
                var removeEdits = AttributeTextEditBuilder.BuildRemoveEdits(edit.Index, memberTarget2, removing.Contains, sourceText);
                if (removeEdits.Count > 0)
                {
                    textEdits.AddRange(removeEdits);
                    appliedIndexes.Add(edit.Index);
                    removedAttributes.AddRange(removing.Select(a => DescribeRemoved(edit.TargetName, a)));
                }
            }
        }

        if (failures.Count > 0)
        {
            // Nothing has been written at this point: the batch aborts.
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, textEdits, out var applyError);
        if (updatedText == null)
        {
            var overlap = new BatchEditFailure(-1, filePath.ToString(), FailureCode.InvalidArgument, applyError ?? "Attribute edits could not be applied.");
            throw new BatchEditException(overlap.Message, new List<BatchEditFailure> { overlap });
        }

        return new AttributeRemovalResult(
            new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                UpdatedText = updatedText,
                AppliedEditIndexes = appliedIndexes
            },
            removedAttributes);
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
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = MemberRefactoringNotFound.ModifierMessage(modifier, targetName, target),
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

    public async Task<DocumentEditResult> AddAttributeAsync(FilePathWrapper filePath, string targetName, string attributeSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: invalid member source.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var attrLists = AttributeTextEditBuilder.ParseAttributeLists(attributeSource);
        if (attrLists.Count == 0)
        {
            throw new InvalidArgumentException("Cannot edit: invalid attribute source.");
        }

        // Try member first, then type declaration
        SyntaxNode? targetNode = null;
        var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        var ownTypeCandidates = allCandidates.Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum).ToList();
        var memberCandidates = SyntaxTargetResolver.IncludeOwnTypeBesideConstructors(
            allCandidates.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList(),
            ownTypeCandidates);
        var memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node;
        if (memberNode != null)
        {
            targetNode = memberNode;
        }

        if (targetNode == null)
        {
            var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
                .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                .ToList();
            var typeNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node;
            if (typeNode != null)
            {
                targetNode = typeNode;
            }
        }

        if (targetNode == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        // Insert only the attribute list as a text edit: replacing the target node and formatting it would re-format
        // every member of a type that merely needed one attribute line (see AttributeTextEditBuilder).
        var eol = _workspaceManager.ResolveEol(filePath.ToString(), sourceText.ToString());
        var addEdits = AttributeTextEditBuilder.BuildAddEdits(0, targetNode, attrLists, sourceText, eol);
        if (addEdits.Count == 0)
        {
            // Every attribute is already on the target: nothing to write, not an error.
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "// Attribute already present; nothing to add.",
                UpdatedText = sourceText.ToString()
            };
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, addEdits, out var applyError);
        if (updatedText == null)
        {
            throw new TargetIneligibleException(applyError ?? "Attribute edit could not be applied.");
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText
        };
    }

    /// <summary>The attributes of <paramref name="target"/> that <paramref name="existingAttribute"/> names (shared by the single and batch routes).</summary>
    private static List<AttributeSyntax> MatchExistingAttributes(SyntaxNode target, string existingAttribute)
    {
        var lists = target is MemberDeclarationSyntax member ? member.AttributeLists : default;
        return AttributeTextEditBuilder.FindMatchingAttributes(lists.SelectMany(l => l.Attributes), existingAttribute);
    }

    /// <summary>
    /// The refusal for a replace whose <c>existingAttribute</c> names several attributes. One row per match with its
    /// file, line and argument text (facts only); the message names the retry.
    /// </summary>
    private static AmbiguousTargetException BuildAmbiguousAttributeMatch(string filePath, string targetName, string existingAttribute, SourceText text, IReadOnlyList<AttributeSyntax> matches)
    {
        var candidates = matches
            .Select(a => new AmbiguousCandidate(filePath, text.Lines.GetLineFromPosition(a.SpanStart).LineNumber + 1, "attribute", a.ToString(), targetName, a.ToString(), null, true))
            .ToList();
        var described = string.Join("; ", candidates.Select(c => $"line {c.Line} `{c.Signature}`"));
        return new AmbiguousTargetException(
            $"Cannot replace attribute '{existingAttribute}' on '{targetName}' in '{filePath}': {matches.Count} attributes match: {described}. "
            + "Next: repeat the call with existingAttribute set to the full text of the one attribute to replace, including its arguments.",
            candidates);
    }

    /// <summary>The report row for one attribute removed from <paramref name="targetName"/> (shared by the single and batch routes).</summary>
    private static RemovedAttribute DescribeRemoved(string targetName, AttributeSyntax attribute)
        => new(targetName, AttributeTextEditBuilder.GetAttributeName(attribute), attribute.ToString());

    public async Task<DocumentEditResult> ReplaceAttributeAsync(FilePathWrapper filePath, string targetName, string oldAttributeName, string newAttributeSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: invalid syntax root.");
        }

        // Parse new attribute: every attribute of every list replaces the matched one (Q6)
        var newAttributes = AttributeTextEditBuilder.ParseAttributeLists(newAttributeSource).SelectMany(l => l.Attributes).ToList();
        if (newAttributes.Count == 0)
        {
            throw new InvalidArgumentException("Cannot edit: invalid new attribute source.");
        }

        // Locate target node (member first, then type)
        SyntaxNode? targetNode = null;
        var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        var typeCandidates = allCandidates
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        var memberCandidates = SyntaxTargetResolver.IncludeOwnTypeBesideConstructors(
            allCandidates.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList(),
            typeCandidates);
        var memberTarget = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node;
        if (memberTarget != null)
        {
            targetNode = memberTarget;
        }
        else
        {
            targetNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node;
        }

        if (targetNode == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        // Find the attribute within the target's attribute lists: several matches are Ambiguous, none is NotFound
        var matches = MatchExistingAttributes(targetNode, oldAttributeName);
        if (matches.Count > 1)
        {
            throw BuildAmbiguousAttributeMatch(filePath.ToString(), targetName, oldAttributeName, sourceText, matches);
        }

        if (matches is not [var oldAttr])
        {
            // The retry names the tool parameter (ModifyAttribute's existingAttribute), not this method's oldAttributeName: the caller sets the tool's.
            throw MemberRefactoringNotFound.Attribute(oldAttributeName, targetName, targetNode, filePath.ToString(), "existingAttribute");
        }

        var textEdit = AttributeTextEditBuilder.BuildReplaceEdit(0, oldAttr, newAttributes, await _workspaceManager.ResolveEolAsync(document, cancellationToken));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = AttributeTextEditBuilder.TryApply(sourceText, [textEdit], out _)!
        };
    }

    public async Task<AttributeRemovalResult> RemoveAttributeAsync(FilePathWrapper filePath, string targetName, string attributeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        MemberDeclarationSyntax? memberTarget = null;
        var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        var ownTypeCandidates = allCandidates.Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum).ToList();
        var memberCandidates = SyntaxTargetResolver.IncludeOwnTypeBesideConstructors(
            allCandidates.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList(),
            ownTypeCandidates);
        memberTarget = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (memberTarget == null)
        {
            var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
                .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                .ToList();
            memberTarget = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as MemberDeclarationSyntax;
        }

        if (memberTarget == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        var removed = MatchExistingAttributes(memberTarget, attributeName);
        if (removed.Count == 0)
        {
            throw MemberRefactoringNotFound.Attribute(attributeName, targetName, memberTarget, filePath.ToString(), "existingAttribute");
        }

        var newAttrLists = memberTarget.AttributeLists.Select(al => al.WithAttributes(SyntaxFactory.SeparatedList(al.Attributes.Where(a => !removed.Contains(a))))).Where(al => al.Attributes.Count > 0).ToList();
        var newMember = memberTarget.WithAttributeLists(SyntaxFactory.List(newAttrLists));
        var removalEdit = new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, memberTarget, newMember, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
        return new AttributeRemovalResult(removalEdit, removed.Select(a => DescribeRemoved(targetName, a)).ToList());
    }

    public async Task<DocumentEditResult> AddBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, typeName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw MemberRefactoringNotFound.Type(typeName, root, filePath.ToString());
        }

        // Idempotency check
        if (BaseTypeTextEditBuilder.IsAlreadyListed((await document.GetSemanticModelAsync(cancellationToken))!, container, baseTypeName))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "// Cannot edit: base type already exists.",
                UpdatedText = root!.ToFullString()
            };
        }

        var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(baseTypeName));
        var newContainer = container.AddBaseListTypes(baseType);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> RemoveBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, typeName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw MemberRefactoringNotFound.Type(typeName, root, filePath.ToString());
        }

        if (container.BaseList == null)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = MemberRefactoringNotFound.BaseTypeMessage(baseTypeName, typeName, container),
                UpdatedText = root.ToFullString()
            };
        }

        var matches = BaseTypeTextEditBuilder.FindMatches(container.BaseList, baseTypeName);
        var remaining = container.BaseList.Types.Where(t => !matches.Contains(t)).ToList();
        if (remaining.Count == container.BaseList.Types.Count)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = MemberRefactoringNotFound.BaseTypeMessage(baseTypeName, typeName, container),
                UpdatedText = root.ToFullString()
            };
        }

        var newContainer = remaining.Count == 0 ? container.WithBaseList(null) : container.WithBaseList(container.BaseList.WithTypes(SyntaxFactory.SeparatedList(remaining)));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Batch form of <see cref="AddBaseTypeAsync"/>/<see cref="RemoveBaseTypeAsync"/>: same execution
    /// model as <see cref="ApplyModifierBatchAsync"/>. Resolve every edit's type target via <see cref="SyntaxTargetResolver"/>
    /// against ONE original root, reject same-node collisions, then apply all edits as text spans
    /// against the original text via <see cref="AttributeTextEditBuilder.TryApply"/> (so a nested type and its containing
    /// type compose); overlapping spans are rejected with a message naming both edits. AppliedEditIndexes lists the edits applied.
    /// </summary>
    public async Task<DocumentEditResult> ApplyBaseTypeBatchAsync(FilePathWrapper filePath, IReadOnlyList<BaseTypeBatchItem> edits, CancellationToken cancellationToken = default)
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
        var resolvedTargets = new Dictionary<int, BaseTypeDeclarationSyntax>();
        foreach (var edit in edits)
        {
            try
            {
                var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, edit.TypeName, cancellationToken)
                    .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                    .ToList();
                var container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;
                if (container == null)
                {
                    var detail = MemberRefactoringNotFound.BatchDetail(edit.Index, edit.TypeName, "type", "typeName", MemberRefactoringNotFound.TypeNames(root), filePath.ToString());
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.NotFound, detail.Message) { Facts = detail.Facts });
                    continue;
                }
                resolvedTargets[edit.Index] = container;
            }
            catch (SentinelException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TypeName}): {ex.Message}") { Facts = ex.Facts });
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var seen = new Dictionary<BaseTypeDeclarationSyntax, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TypeName;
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

        // Text-span edits against the ORIGINAL text (same approach as ApplyAttributeBatchAsync). Folding ReplaceNode over
        // type nodes silently dropped a nested type's edit when its containing type was also edited, because the
        // replacement of an ancestor discards the descendant's pending replacement.
        var textEdits = new List<AttributeTextEditBuilder.TextEdit>();
        var appliedIndexes = new List<int>();
        foreach (var edit in edits)
        {
            var container = resolvedTargets[edit.Index];
            if (edit.Action == AddRemoveAction.add)
            {
                if (BaseTypeTextEditBuilder.IsAlreadyListed((await document.GetSemanticModelAsync(cancellationToken))!, container, edit.BaseTypeName))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type already exists."));
                    continue;
                }
                textEdits.Add(BaseTypeTextEditBuilder.BuildAddEdit(edit.Index, container, edit.BaseTypeName));
                appliedIndexes.Add(edit.Index);
            }
            else
            {
                var removeEdit = BaseTypeTextEditBuilder.BuildRemoveEdit(edit.Index, container, edit.BaseTypeName);
                if (removeEdit is null)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type '{edit.BaseTypeName}' not found."));
                    continue;
                }
                textEdits.Add(removeEdit.Value);
                appliedIndexes.Add(edit.Index);
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, textEdits, out var overlapError);
        if (updatedText is null)
        {
            var overlap = new BatchEditFailure(-1, filePath.ToString(), FailureCode.InvalidArgument, overlapError ?? "Edits change overlapping source text. Split these into separate calls.");
            throw new BatchEditException(overlap.Message, new List<BatchEditFailure> { overlap });
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText,
            AppliedEditIndexes = appliedIndexes
        };
    }
}
