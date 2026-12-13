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
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Basic;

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
    /// Sets an enum's complete member list in one pass -> covers add, remove, and reorder.
    /// <paramref name = "values"/> is a comma-separated "Name[=IntValue]" list (or a JSON array of
    /// such strings - both shapes are accepted) in the desired final
    /// order. Members whose name is retained keep their existing explicit value unless the caller
    /// supplies an override; members omitted from <paramref name = "values"/> are removed; names not
    /// currently present are added (in the position given). The returned DocumentEditResult.Message
    /// summarizes what was added/removed/reordered so callers can verify the diff matched intent.
    /// Members that were already explicit in the source keep their literal value regardless of new
    /// position (same as a hand-edit would); members that were implicit take the next ordinal from
    /// their predecessor in the NEW order -> same renumbering behavior as manually retyping the enum
    /// body -> so a mid-list insert or removal can shift a retained implicit member's underlying
    /// value. Pass "=N" explicitly for any member whose numeric value must not move.
    /// </summary>
    public async Task<DocumentEditResult> ModifyEnumAsync(FilePathWrapper filePath, string enumName, string values, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: cannot parse file.");
        }

        BaseTypeDeclarationSyntax? enumNode = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, enumName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        enumNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (enumNode == null || enumNode is not EnumDeclarationSyntax)
        {
            throw MemberRefactoringNotFound.Enum(enumName, root, filePath.ToString());
        }

        var enumDecl = (EnumDeclarationSyntax)enumNode;
        var requested = new List<(string Name, int? Value)>();
        var parsedValues = DelimitedListParser.ParseStringOrJsonArrayToList(values, out var valuesError);
        if (valuesError != null)
        {
            throw new ToolInvalidArgumentException($"Cannot edit: {valuesError}");
        }

        foreach (var raw in parsedValues!)
        {
            var token = raw.Trim();
            var eq = token.IndexOf('=');
            if (eq < 0)
            {
                requested.Add((token, null));
                continue;
            }

            var name = token[..eq].Trim();
            var valueText = token[(eq + 1)..].Trim();
            if (!int.TryParse(valueText, out var explicitValue))
            {
                throw new ToolInvalidArgumentException($"Cannot edit: '{valueText}' in '{token}' is not a valid integer explicit value.");
            }

            requested.Add((name, explicitValue));
        }

        if (requested.Count == 0)
        {
            throw new ToolInvalidArgumentException("Cannot edit: values must contain at least one member name.");
        }

        var duplicates = requested.GroupBy(r => r.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new ToolInvalidArgumentException($"Cannot edit: duplicate member name(s) in values: {string.Join(", ", duplicates)}.");
        }

        var existingMembers = enumDecl.Members.ToList();
        var existingByName = existingMembers.ToDictionary(m => m.Identifier.Text, m => m, StringComparer.Ordinal);
        var existingNamesInOrder = existingMembers.Select(m => m.Identifier.Text).ToList();
        var requestedNames = requested.Select(r => r.Name).ToList();
        var added = requestedNames.Where(n => !existingByName.ContainsKey(n)).ToList();
        var removed = existingNamesInOrder.Where(n => !requestedNames.Contains(n)).ToList();
        var retainedOldOrder = existingNamesInOrder.Where(requestedNames.Contains).ToList();
        var retainedNewOrder = requestedNames.Where(existingByName.ContainsKey).ToList();
        bool reordered = !retainedOldOrder.SequenceEqual(retainedNewOrder);
        bool valueChanged = requested.Any(r => r.Value.HasValue && existingByName.TryGetValue(r.Name, out var existingMember) && GetExistingExplicitValue(existingMember) != r.Value);
        if (added.Count == 0 && removed.Count == 0 && !reordered && !valueChanged)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = sourceText.ToString(),
                Message = "// No change: requested values already match the current member list and order."
            };
        }

        var newMembers = new List<EnumMemberDeclarationSyntax>();
        foreach (var (name, explicitValue) in requested)
        {
            EnumMemberDeclarationSyntax member = existingByName.TryGetValue(name, out var existingMember) ? existingMember : SyntaxFactory.EnumMemberDeclaration(name);
            if (explicitValue.HasValue)
            {
                member = member.WithEqualsValue(SyntaxFactory.EqualsValueClause(SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(explicitValue.Value))));
            }

            newMembers.Add(member);
        }

        // Detect duplicate effective values -> e.g. inserting a new implicit member ahead of an
        // already-explicit one shifts the implicit member's auto-numbered value into a collision
        // that C# permits silently. Fail loudly instead of producing a duplicate-valued enum.
        var effectiveValues = new List<(string Name, int Value)>();
        int nextImplicit = 0;
        foreach (var member in newMembers)
        {
            int value = member.EqualsValue?.Value is LiteralExpressionSyntax { Token.Value: int explicitVal } ? explicitVal : nextImplicit;
            effectiveValues.Add((member.Identifier.Text, value));
            nextImplicit = value + 1;
        }

        var valueCollisions = effectiveValues.GroupBy(v => v.Value).Where(g => g.Count() > 1).Select(g => $"{string.Join(" and ", g.Select(m => m.Name))} both = {g.Key}").ToList();
        if (valueCollisions.Count > 0)
        {
            throw new ToolInvalidArgumentException($"Cannot edit: this would produce duplicate enum values ({string.Join("; ", valueCollisions)}). " + "Pass an explicit '=N' for the member(s) whose value must change to avoid the collision.");
        }

        var newEnumNode = enumDecl.WithMembers(SyntaxFactory.SeparatedList(newMembers));
        var updatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, enumDecl, newEnumNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        var summary = new List<string>();
        if (added.Count > 0)
        {
            summary.Add($"added {string.Join(", ", added)}");
        }

        if (removed.Count > 0)
        {
            summary.Add($"removed {string.Join(", ", removed)}");
        }

        if (reordered)
        {
            summary.Add("reordered");
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText,
            Message = string.Join("; ", summary)
        };
        static int? GetExistingExplicitValue(EnumMemberDeclarationSyntax member) => member.EqualsValue?.Value is LiteralExpressionSyntax { Token.Value: int existingValue } ? existingValue : null;
    }

    /// <summary>
    /// Enum equivalent of AddMembersAsync/InsertMemberAfterAsync/InsertMemberBeforeAsync -> enums can't
    /// use those (EnumMemberDeclarationSyntax isn't a MemberDeclarationSyntax, and enum bodies use
    /// comma-separated syntax, not the member grammar SyntaxFactory.ParseMemberDeclaration expects).
    /// <paramref name="newMemberToken"/> is a single "Name" or "Name=IntValue" token, matching one
    /// entry of ModifyEnumAsync's values list -> not a full member declaration. Internally reads the
    /// enum's current members, splices the new token at the position implied by
    /// afterMemberName/beforeMemberName (append to the end when both are null), and delegates the
    /// actual edit to ModifyEnumAsync so renumbering/collision-detection logic isn't duplicated.
    /// </summary>
    public async Task<DocumentEditResult> AddEnumMemberAsync(FilePathWrapper filePath, string enumName, string newMemberToken, string? afterMemberName = null, string? beforeMemberName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var existing = await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken);

        var newToken = newMemberToken.Trim();
        var newName = newToken.Split('=')[0].Trim();
        if (existing.Any(m => m.Name == newName))
        {
            throw new ToolTargetIneligibleException($"Cannot edit: enum '{enumName}' already has a member named '{newName}'. Use operation 'replace' to change it.");
        }

        var names = existing.Select(m => m.Signature).ToList();
        if (afterMemberName != null)
        {
            var idx = existing.FindIndex(m => m.Name == afterMemberName);
            if (idx < 0)
            {
                throw new ToolNotFoundException(MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage("insertAfterMemberName", afterMemberName, "enum", enumName, existing.Select(m => m.Name).OfType<string>().ToList(), 0), MissingTargetKinds.EnumMember, afterMemberName);
            }

            names.Insert(idx + 1, newToken);
        }
        else if (beforeMemberName != null)
        {
            var idx = existing.FindIndex(m => m.Name == beforeMemberName);
            if (idx < 0)
            {
                throw new ToolNotFoundException(MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage("insertBeforeMemberName", beforeMemberName, "enum", enumName, existing.Select(m => m.Name).OfType<string>().ToList(), 0), MissingTargetKinds.EnumMember, beforeMemberName);
            }

            names.Insert(idx, newToken);
        }
        else
        {
            names.Add(newToken);
        }

        return await ModifyEnumAsync(filePath, enumName, string.Join(",", names), contextSnippet, lineBefore, lineAfter, cancellationToken);
    }

    /// <summary>
    /// Enum equivalent of RemoveMemberAsync. Reads the enum's current members, drops the named one,
    /// and delegates to ModifyEnumAsync (which treats "in existing but not in the requested list" as
    /// a removal) so renumbering logic isn't duplicated.
    /// </summary>
    public async Task<DocumentEditResult> RemoveEnumMemberAsync(FilePathWrapper filePath, string enumName, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var existing = await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken);

        if (!existing.Any(m => m.Name == memberName))
        {
            throw MemberRefactoringNotFound.EnumMember(memberName, enumName, existing.Select(m => m.Name).OfType<string>(), filePath.ToString());
        }

        var names = existing.Where(m => m.Name != memberName).Select(m => m.Signature).ToList();
        if (names.Count == 0)
        {
            throw new ToolTargetIneligibleException($"Cannot edit: removing '{memberName}' would leave enum '{enumName}' with no members.");
        }

        return await ModifyEnumAsync(filePath, enumName, string.Join(",", names), contextSnippet, lineBefore, lineAfter, cancellationToken);
    }

    /// <summary>
    /// Enum equivalent of ReplaceMemberAsync. Reads the enum's current members, substitutes the named
    /// one with <paramref name="newMemberToken"/> ("Name" or "Name=IntValue") at the same position,
    /// and delegates to ModifyEnumAsync.
    /// </summary>
    public async Task<DocumentEditResult> ReplaceEnumMemberAsync(FilePathWrapper filePath, string enumName, string memberName, string newMemberToken, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var existing = await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken);

        var idx = existing.FindIndex(m => m.Name == memberName);
        if (idx < 0)
        {
            throw MemberRefactoringNotFound.EnumMember(memberName, enumName, existing.Select(m => m.Name).OfType<string>(), filePath.ToString());
        }

        var names = existing.Select(m => m.Signature).ToList();
        names[idx] = newMemberToken.Trim();
        return await ModifyEnumAsync(filePath, enumName, string.Join(",", names), contextSnippet, lineBefore, lineAfter, cancellationToken);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.NotFound, MemberRefactoringNotFound.BatchMessage(edit.Index, edit.TargetName, "declaration", "targetName", MemberRefactoringNotFound.MemberNames(root), filePath.ToString())));
                    continue;
                }
                resolvedTargets[edit.Index] = target;
            }
            catch (ToolException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}"));
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        // Same-node collision check: two edits resolving to the identical declaration is the node-identity
        // equivalent of ReplaceSnippet batch's span-overlap rejection -> reject before building any replacement.
        var seen = new Dictionary<MemberDeclarationSyntax, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TargetName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] both resolve to the same target in '{filePath}'. Split these into separate calls."));
            }
            else
            {
                seen[kvp.Value] = kvp.Key;
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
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
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): modifier already exists."));
                    continue;
                }
                var token = SyntaxFactory.Token(kind).WithTrailingTrivia(SyntaxFactory.Space);
                replacements[target] = target.WithModifiers(target.Modifiers.Add(token));
            }
            else
            {
                if (!target.Modifiers.Any(m => m.IsKind(kind)))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): modifier not found."));
                    continue;
                }
                replacements[target] = target.WithModifiers(SyntaxFactory.TokenList(target.Modifiers.Where(m => !m.IsKind(kind))));
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var replaced = await RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync(document, root, replacements, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        if (!replaced.AllReplacementsApplied)
        {
            // A replacement whose target could not be located in the evolving tree used to be skipped silently, so the
            // tool reported success for an edit that was never written. Name each affected edit and refuse to write.
            var unlocated = edits
                .Where(e => resolvedTargets.TryGetValue(e.Index, out var node) && replaced.UnlocatedNodes.Contains(node))
                .Select(e => new BatchEditFailure(e.Index, e.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{e.Index}] ({e.TargetName}): the target could not be located after other edits in this batch changed the tree (it is nested inside, or overlaps, another edit's target in '{filePath}'). Split these edits into separate calls."))
                .ToList();
            if (unlocated.Count == 0)
            {
                unlocated.Add(new BatchEditFailure(-1, filePath.ToString(), ToolErrorCode.InvalidArgument, $"'{filePath}': {replaced.UnlocatedNodes.Count} edit(s) could not be applied because their targets could not be located. Split these edits into separate calls."));
            }
            throw new ToolBatchEditException(string.Join("\n", unlocated.Select(f => f.Message)), unlocated);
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
    public async Task<DocumentEditResult> ApplyAttributeBatchAsync(FilePathWrapper filePath, IReadOnlyList<AttributeBatchItem> edits, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
                if (targetNode == null)
                {
                    targetNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                        (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node;
                }

                if (targetNode == null)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.NotFound, MemberRefactoringNotFound.BatchMessage(edit.Index, edit.TargetName, "declaration", "targetName", MemberRefactoringNotFound.MemberNames(root), filePath.ToString())));
                    continue;
                }
                resolvedTargets[edit.Index] = targetNode;
            }
            catch (ToolException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}"));
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        // Same-node collision: two edits on the identical declaration. A type and a member inside it are NOT a collision
        // any more - text-span edits compose across ancestor/descendant targets.
        var seen = new Dictionary<SyntaxNode, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TargetName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] resolve to the same target in '{filePath}'. Split these into separate calls."));
            }
            else
            {
                seen[kvp.Value] = kvp.Key;
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var eol = _workspaceManager.ResolveEol(filePath.ToString(), sourceText.ToString());
        var textEdits = new List<AttributeTextEditBuilder.TextEdit>();
        var appliedIndexes = new List<int>();
        var removedAttributes = new List<(string TargetName, AttributeSyntax Attribute)>();
        foreach (var edit in edits)
        {
            var targetNode = resolvedTargets[edit.Index];

            if (edit.Action == AttributeModifyAction.add)
            {
                var addLists = AttributeTextEditBuilder.ParseAttributeLists(edit.ExistingAttribute);
                if (addLists.Count == 0)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): invalid attribute source."));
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
                catch (ToolInvalidArgumentException ex)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}"));
                    continue;
                }
            }
            else if (edit.Action == AttributeModifyAction.replace)
            {
                if (string.IsNullOrEmpty(edit.NewAttribute))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): newAttribute is required for action 'replace'."));
                    continue;
                }
                var newAttributes = AttributeTextEditBuilder.ParseAttributeLists(edit.NewAttribute).SelectMany(l => l.Attributes).ToList();
                if (newAttributes.Count == 0)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): invalid new attribute source."));
                    continue;
                }
                var matches = MatchExistingAttributes(targetNode, edit.ExistingAttribute);
                if (matches.Count > 1)
                {
                    var ambiguous = BuildAmbiguousAttributeMatch(filePath.ToString(), edit.TargetName, edit.ExistingAttribute, sourceText, matches);
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ambiguous.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ambiguous.Message}"));
                    continue;
                }

                if (matches is not [var oldAttr])
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): attribute '{edit.ExistingAttribute}' not found on target."));
                    continue;
                }
                try
                {
                    textEdits.Add(AttributeTextEditBuilder.BuildReplaceEdit(edit.Index, oldAttr, newAttributes, eol));
                }
                catch (ToolInvalidArgumentException ex)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TargetName}): {ex.Message}"));
                    continue;
                }

                appliedIndexes.Add(edit.Index);
            }
            else
            {
                if (targetNode is not MemberDeclarationSyntax memberTarget2)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TargetName}): action 'remove' requires a declaration target."));
                    continue;
                }
                var removing = MatchExistingAttributes(memberTarget2, edit.ExistingAttribute);
                var removeEdits = AttributeTextEditBuilder.BuildRemoveEdits(edit.Index, memberTarget2, removing.Contains, sourceText);
                if (removeEdits.Count > 0)
                {
                    textEdits.AddRange(removeEdits);
                    appliedIndexes.Add(edit.Index);
                    removedAttributes.AddRange(removing.Select(a => (edit.TargetName, a)));
                }
            }
        }

        if (failures.Count > 0)
        {
            // Nothing has been written at this point: the batch aborts.
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, textEdits, out var applyError);
        if (updatedText == null)
        {
            var overlap = new BatchEditFailure(-1, filePath.ToString(), ToolErrorCode.InvalidArgument, applyError ?? "Attribute edits could not be applied.");
            throw new ToolBatchEditException(overlap.Message, new List<BatchEditFailure> { overlap });
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText,
            AppliedEditIndexes = appliedIndexes,
            // TODO: typed removed-attribute report (TODO.md "Typed removed-attribute report for ModifyAttribute")
            Warnings = FormatRemovedAttributeReport(removedAttributes)
        };
    }

    public async Task<DocumentEditResult> AddModifierAsync(FilePathWrapper filePath, string targetName, string modifier, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: invalid member source.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var attrLists = AttributeTextEditBuilder.ParseAttributeLists(attributeSource);
        if (attrLists.Count == 0)
        {
            throw new ToolInvalidArgumentException("Cannot edit: invalid attribute source.");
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
            throw new ToolTargetIneligibleException(applyError ?? "Attribute edit could not be applied.");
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
    private static ToolAmbiguousMatchException BuildAmbiguousAttributeMatch(string filePath, string targetName, string existingAttribute, SourceText text, IReadOnlyList<AttributeSyntax> matches)
    {
        var candidates = matches
            .Select(a => new AmbiguousCandidate(filePath, text.Lines.GetLineFromPosition(a.SpanStart).LineNumber + 1, "attribute", a.ToString(), targetName, a.ToString(), null, true))
            .ToList();
        var described = string.Join("; ", candidates.Select(c => $"line {c.Line} `{c.Signature}`"));
        return new ToolAmbiguousMatchException(
            $"Cannot replace attribute '{existingAttribute}' on '{targetName}' in '{filePath}': {matches.Count} attributes match: {described}. "
            + "Next: repeat the call with existingAttribute set to the full text of the one attribute to replace, including its arguments.",
            candidates);
    }

    /// <summary>
    /// The one wording definition of the attribute-removal report: one line per (target, attribute name) group. A group of
    /// one reads as a single attribute (name, source text); a group of several as multiple same-named attributes (name,
    /// count, each removed attribute's source text).
    /// </summary>
    private static List<string> FormatRemovedAttributeReport(IEnumerable<(string TargetName, AttributeSyntax Attribute)> removed)
    {
        var lines = new List<string>();
        foreach (var group in removed.GroupBy(r => (r.TargetName, Name: AttributeTextEditBuilder.GetAttributeName(r.Attribute))))
        {
            var sources = group.Select(r => $"`{r.Attribute}`").ToList();
            lines.Add(sources.Count == 1
                ? $"Removed single attribute '{group.Key.Name}' from '{group.Key.TargetName}': {sources[0]}."
                : $"Removed multiple same-named attributes '{group.Key.Name}' from '{group.Key.TargetName}': {sources.Count} attributes: {string.Join(", ", sources)}.");
        }

        return lines;
    }

    public async Task<DocumentEditResult> ReplaceAttributeAsync(FilePathWrapper filePath, string targetName, string oldAttributeName, string newAttributeSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: invalid syntax root.");
        }

        // Parse new attribute: every attribute of every list replaces the matched one (Q6)
        var newAttributes = AttributeTextEditBuilder.ParseAttributeLists(newAttributeSource).SelectMany(l => l.Attributes).ToList();
        if (newAttributes.Count == 0)
        {
            throw new ToolInvalidArgumentException("Cannot edit: invalid new attribute source.");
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

    public async Task<DocumentEditResult> RemoveAttributeAsync(FilePathWrapper filePath, string targetName, string attributeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, memberTarget, newMember, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            // TODO: typed removed-attribute report (TODO.md "Typed removed-attribute report for ModifyAttribute")
            Warnings = FormatRemovedAttributeReport(removed.Select(a => (targetName, a)))
        };
    }

    public async Task<DocumentEditResult> AddBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Syntax root not found.");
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Syntax root not found.");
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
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
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ToolErrorCode.NotFound, MemberRefactoringNotFound.BatchMessage(edit.Index, edit.TypeName, "type", "typeName", MemberRefactoringNotFound.TypeNames(root), filePath.ToString())));
                    continue;
                }
                resolvedTargets[edit.Index] = container;
            }
            catch (ToolException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TypeName}): {ex.Message}"));
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var seen = new Dictionary<BaseTypeDeclarationSyntax, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TypeName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, ToolErrorCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] both resolve to the same target in '{filePath}'. Split these into separate calls."));
            }
            else
            {
                seen[kvp.Value] = kvp.Key;
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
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
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type already exists."));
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
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ToolErrorCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type '{edit.BaseTypeName}' not found."));
                    continue;
                }
                textEdits.Add(removeEdit.Value);
                appliedIndexes.Add(edit.Index);
            }
        }

        if (failures.Count > 0)
        {
            throw new ToolBatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, textEdits, out var overlapError);
        if (updatedText is null)
        {
            var overlap = new BatchEditFailure(-1, filePath.ToString(), ToolErrorCode.InvalidArgument, overlapError ?? "Edits change overlapping source text. Split these into separate calls.");
            throw new ToolBatchEditException(overlap.Message, new List<BatchEditFailure> { overlap });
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
