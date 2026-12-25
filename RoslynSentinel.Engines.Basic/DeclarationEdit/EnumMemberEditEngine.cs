using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits enum members.</summary>
public class EnumMemberEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;

    public EnumMemberEditEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine)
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
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: cannot parse file.");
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
            throw new InvalidArgumentException($"Cannot edit: {valuesError}");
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
                throw new InvalidArgumentException($"Cannot edit: '{valueText}' in '{token}' is not a valid integer explicit value.");
            }

            requested.Add((name, explicitValue));
        }

        if (requested.Count == 0)
        {
            throw new InvalidArgumentException("Cannot edit: values must contain at least one member name.");
        }

        var duplicates = requested.GroupBy(r => r.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new InvalidArgumentException($"Cannot edit: duplicate member name(s) in values: {string.Join(", ", duplicates)}.");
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
            throw new InvalidArgumentException($"Cannot edit: this would produce duplicate enum values ({string.Join("; ", valueCollisions)}). " + "Pass an explicit '=N' for the member(s) whose value must change to avoid the collision.");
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
        var existing = (await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken)).Members.ToList();

        var newToken = newMemberToken.Trim();
        var newName = newToken.Split('=')[0].Trim();
        if (existing.Any(m => m.Name == newName))
        {
            throw new TargetIneligibleException($"Cannot edit: enum '{enumName}' already has a member named '{newName}'. Use operation 'replace' to change it.");
        }

        var names = existing.Select(m => m.Signature).ToList();
        if (afterMemberName != null)
        {
            var idx = existing.FindIndex(m => m.Name == afterMemberName);
            if (idx < 0)
            {
                var miss = MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage(filePath.ToString(), "insertAfterMemberName", afterMemberName, "enum", enumName, existing.Select(m => m.Name).OfType<string>().ToList(), 0);
                throw new NotFoundException(miss.Message, MissingTargetKinds.EnumMember, afterMemberName) { Facts = miss.Facts };
            }

            names.Insert(idx + 1, newToken);
        }
        else if (beforeMemberName != null)
        {
            var idx = existing.FindIndex(m => m.Name == beforeMemberName);
            if (idx < 0)
            {
                var miss = MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage(filePath.ToString(), "insertBeforeMemberName", beforeMemberName, "enum", enumName, existing.Select(m => m.Name).OfType<string>().ToList(), 0);
                throw new NotFoundException(miss.Message, MissingTargetKinds.EnumMember, beforeMemberName) { Facts = miss.Facts };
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
        var existing = (await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken)).Members;

        if (!existing.Any(m => m.Name == memberName))
        {
            throw MemberRefactoringNotFound.EnumMember(memberName, enumName, existing.Select(m => m.Name).OfType<string>(), filePath.ToString());
        }

        var names = existing.Where(m => m.Name != memberName).Select(m => m.Signature).ToList();
        if (names.Count == 0)
        {
            throw new TargetIneligibleException($"Cannot edit: removing '{memberName}' would leave enum '{enumName}' with no members.");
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
        var existing = (await _symbolNavigationEngine.GetContainerMembersAsync(filePath, enumName, contextSnippet, lineBefore, lineAfter, cancellationToken)).Members.ToList();

        var idx = existing.FindIndex(m => m.Name == memberName);
        if (idx < 0)
        {
            throw MemberRefactoringNotFound.EnumMember(memberName, enumName, existing.Select(m => m.Name).OfType<string>(), filePath.ToString());
        }

        var names = existing.Select(m => m.Signature).ToList();
        names[idx] = newMemberToken.Trim();
        return await ModifyEnumAsync(filePath, enumName, string.Join(",", names), contextSnippet, lineBefore, lineAfter, cancellationToken);
    }
}
